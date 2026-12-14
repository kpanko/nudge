package nudge.android

import java.io.File
import java.nio.file.Files
import java.time.Instant
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class DeliveriesTest {
    private val server = MockWebServer()
    private val dir: File = Files.createTempDirectory("deliveries").toFile()
    private val now = Instant.parse("2026-11-20T12:00:00Z").toEpochMilli()
    private val minute = 60L * 1000

    @After
    fun stop() {
        server.shutdown()
        dir.deleteRecursively()
    }

    private fun firing(
        item: String = "a",
        fireAt: Long = now,
        completed: Boolean = false,
        snoozedUntilMs: Long? = null,
    ) = Firing(
        key = "r-$item@$fireAt",
        itemId = item,
        reminderId = "r-$item",
        fireAtMs = fireAt,
        state = FiringState.Showing,
        alarmAtMs = fireAt,
        code = 1,
        completed = completed,
        snoozedUntilMs = snoozedUntilMs,
    )

    private fun copyWith(vararg items: String) = LocalCopy(
        cursor = 1,
        timeZone = "America/New_York",
        items = items.map { Fixtures.item(it, "Item $it") },
        reminderTimes = emptyList(),
        projects = emptyList(),
        contexts = emptyList(),
    )

    @Test
    fun entry_SaysWhichFiringAndWhen() {
        val entry = DeliveryEntry.of(
            firing(),
            DeliveryKind.Snoozed,
            now + minute,
            untilMs = now + 11 * minute,
        )

        assertEquals("r-a", entry.reminderId)
        assertEquals("2026-11-20T12:00:00Z", entry.fireAt)
        assertEquals("snoozed", entry.kind)
        assertEquals("2026-11-20T12:01:00Z", entry.at)
        assertEquals("2026-11-20T12:11:00Z", entry.until)
    }

    @Test
    fun entry_NamesTheFiringAsTheServerWroteIt() {
        val written = "2026-11-20T12:00:00.1234567Z"

        val entry = DeliveryEntry.of(
            firing().copy(fireAt = written),
            DeliveryKind.Fired,
            now,
        )

        assertEquals(written, entry.fireAt)
    }

    @Test
    fun plan_KeepsTheFireTimeAsWritten_ForNewAndKnownFirings() {
        val written = "2026-11-20T19:00:00.5000000Z"
        val time = ReminderTime("a", "r1", written)
        val copy = copyWith("a").copy(reminderTimes = listOf(time))
        val old = Firings.plan(copy, FiringBook(), emptySet(), now).book
        val unwritten = old.copy(firings = old.firings.map { it.copy(fireAt = null) })

        val planned = Firings.plan(copy, unwritten, emptySet(), now).book

        assertEquals(written, old.firings.single().fireAt)
        assertEquals(written, planned.firings.single().fireAt)
    }

    @Test
    fun missed_TwoRemindersAtOneTime_AreTwoRows() {
        val book = FiringBook(
            listOf(
                firing("a").copy(key = "r1@t", reminderId = "r1"),
                firing("a").copy(key = "r2@t", reminderId = "r2"),
            ),
        )

        val missed = missedReminders(copyWith("a"), book, emptySet(), now)

        assertEquals(listOf("r1@t", "r2@t"), missed.map { it.key })
    }

    @Test
    fun queue_KeepsEachServersEntries_AndDropsTheOldestPastTheLimit() {
        val file = File(dir, "deliveries.json")
        val mine = DeliveryQueue(file, "https://mine.example")
        val other = DeliveryQueue(file, "https://other.example")
        other.add(listOf(DeliveryEntry.of(firing(), DeliveryKind.Fired, now)))
        val many = (0..DeliveryQueue.MAX).map {
            DeliveryEntry.of(firing(), DeliveryKind.Fired, now + it)
        }

        mine.add(many)

        assertEquals(DeliveryQueue.MAX, mine.load().size + other.load().size)
        assertEquals(many.last().id, mine.load().last().id)
        mine.remove(setOf(many.last().id))
        assertFalse(mine.load().any { it.id == many.last().id })
    }

    @Test
    fun client_SendsTheEntriesWithTheToken() = runTest {
        server.enqueue(MockResponse().setBody("""{"received":1,"stored":1}"""))
        val entry = DeliveryEntry.of(firing(), DeliveryKind.Shown, now)

        NudgeClient(server.url("/").toString(), "invented-token")
            .deliveries(listOf(entry))

        val request = server.takeRequest()
        assertEquals("/api/deliveries", request.path)
        assertEquals("Bearer invented-token", request.getHeader("Authorization"))
        val sent = Json.parseToJsonElement(request.body.readUtf8())
            .jsonObject["deliveries"]!!.jsonArray.single().jsonObject
        assertEquals(entry.id, sent["id"]!!.jsonPrimitive.content)
        assertEquals("shown", sent["kind"]!!.jsonPrimitive.content)
        assertNull(sent["until"])
        assertNull(sent["server"])
    }

    @Test
    fun client_ServerError_IsTriedAgainLater() = runTest {
        server.enqueue(MockResponse().setResponseCode(503))

        try {
            NudgeClient(server.url("/").toString(), "invented-token")
                .deliveries(listOf(DeliveryEntry.of(firing(), DeliveryKind.Fired, now)))
            fail("no failure")
        } catch (e: SyncFailure) {
            assertTrue(e.message!!.contains("503"))
        }
    }

    @Test
    fun missed_IsWhatCameDueWithoutAnAnswer() {
        val book = FiringBook(
            listOf(
                firing("due"),
                firing("later", fireAt = now + minute),
                firing("done", completed = true),
                firing("snoozed", snoozedUntilMs = now + minute),
                firing("snoozeOver", snoozedUntilMs = now - minute),
                firing("hidden"),
                firing("gone"),
            ),
        )
        val copy = copyWith("due", "later", "done", "snoozed", "snoozeOver", "hidden")

        val missed = missedReminders(copy, book, setOf("hidden"), now)

        assertEquals(
            listOf("due", "snoozeOver"),
            missed.map { it.item.id },
        )
    }

    @Test
    fun completing_MarksFiringsCompleted_NotJustDone() {
        val time = ReminderTime("a", "r1", "2026-11-20T11:00:00Z")
        val copy = copyWith("a").copy(reminderTimes = listOf(time))
        val book = Firings.plan(copy, FiringBook(), emptySet(), now).book

        val completed = Firings.completeItem(book, "a")
        val planned = Firings.plan(copy, book, setOf("a"), now).book
        val old = Firings.plan(copy, book, emptySet(), now + 25 * 60 * minute).book

        assertTrue(completed.firings.single().completed)
        assertTrue(planned.firings.single().completed)
        assertFalse(old.firings.single().completed)
    }
}
