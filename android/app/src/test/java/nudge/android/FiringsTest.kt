package nudge.android

import java.time.Instant
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class FiringsTest {
    private val now = Instant.parse("2026-11-20T12:00:00Z").toEpochMilli()
    private val hour = 60L * 60 * 1000

    private fun time(item: String, reminder: String, at: String) =
        ReminderTime(item, reminder, at)

    private fun copyWith(vararg times: ReminderTime) = LocalCopy(
        cursor = 1,
        timeZone = "America/New_York",
        items = times.map { Fixtures.item(it.itemId, "Item ${it.itemId}") }.distinct(),
        reminderTimes = times.toList(),
        projects = emptyList(),
        contexts = emptyList(),
    )

    @Test
    fun newFirings_AreSetForTheirTime_OrNowIfDueInTheLastDay() {
        val copy = copyWith(
            time("a", "r1", "2026-11-20T19:00:00Z"),
            time("b", "r2", "2026-11-20T10:00:00Z"),
            time("c", "r3", "2026-11-18T10:00:00Z"),
        )

        val plan = Firings.plan(copy, FiringBook(), emptySet(), now)

        val byItem = plan.book.firings.associateBy { it.itemId }
        assertEquals(FiringState.Pending, byItem["a"]!!.state)
        assertEquals(now + 7 * hour, byItem["a"]!!.alarmAtMs)
        assertEquals(FiringState.Pending, byItem["b"]!!.state)
        assertEquals(now, byItem["b"]!!.alarmAtMs)
        assertEquals(FiringState.Done, byItem["c"]!!.state)
        assertEquals(setOf(1, 2, 3), plan.book.firings.map { it.code }.toSet())
        assertEquals(4, plan.book.nextCode)
    }

    @Test
    fun knownFirings_KeepTheirStateAndCode() {
        val copy = copyWith(time("a", "r1", "2026-11-20T19:00:00Z"))
        val first = Firings.plan(copy, FiringBook(), emptySet(), now).book
        val snoozed = first.copy(
            firings = first.firings.map {
                it.copy(state = FiringState.Pending, alarmAtMs = now + 9 * hour)
            },
        )

        val again = Firings.plan(copy, snoozed, emptySet(), now + hour)

        assertEquals(snoozed, again.book)
        assertTrue(again.dropped.isEmpty())
    }

    @Test
    fun aNewTimeForTheSameReminder_IsANewFiring_AndTheOldIsDropped() {
        val before = copyWith(time("a", "r1", "2026-11-20T19:00:00Z"))
        val book = Firings.plan(before, FiringBook(), emptySet(), now).book
        val after = copyWith(time("a", "r1", "2026-11-27T19:00:00Z"))

        val plan = Firings.plan(after, book, emptySet(), now)

        assertEquals(listOf(1), plan.dropped.map { it.code })
        assertEquals(listOf(2), plan.book.firings.map { it.code })
    }

    @Test
    fun itemsBeingCompleted_StayDone_AndGoneItemsLoseTheirFirings() {
        val copy = copyWith(
            time("a", "r1", "2026-11-20T19:00:00Z"),
            time("b", "r2", "2026-11-20T19:00:00Z"),
        )
        val book = Firings.plan(copy, FiringBook(), emptySet(), now).book

        val completing = Firings.plan(copy, book, setOf("a"), now)
        // Sent, but the sync after it failed: the copy still has a.
        val sent = Firings.plan(copy, completing.book, emptySet(), now)
        val gone = Firings.plan(null, book, emptySet(), now)

        val states = sent.book.firings.associate { it.itemId to it.state }
        assertTrue(completing.dropped.isEmpty())
        assertEquals(FiringState.Done, states["a"])
        assertEquals(FiringState.Pending, states["b"])
        assertEquals(2, gone.dropped.size)
        assertTrue(gone.book.firings.isEmpty())
    }

    @Test
    fun completingOneFiring_DoesAllOfTheItem_EvenOnceTheQueueEmpties() {
        val copy = copyWith(
            time("a", "r1", "2026-11-20T11:00:00Z"),
            time("a", "r2", "2026-11-20T19:00:00Z"),
            time("b", "r3", "2026-11-20T19:00:00Z"),
        )
        val book = Firings.plan(copy, FiringBook(), emptySet(), now).book

        // Saved before sending; the queue then empties and the sync
        // after it fails, so the copy still has a.
        val done = Firings.completeItem(book, "a")
        val sent = Firings.plan(copy, done, emptySet(), now)

        val states = sent.book.firings.associate { it.reminderId to it.state }
        assertEquals(FiringState.Done, states["r1"])
        assertEquals(FiringState.Done, states["r2"])
        assertEquals(FiringState.Pending, states["r3"])
    }

    @Test
    fun aNewFiringOfAnItemBeingCompleted_IsDone() {
        val copy = copyWith(time("a", "r1", "2026-11-20T19:00:00Z"))

        val plan = Firings.plan(copy, FiringBook(), setOf("a"), now)

        assertEquals(FiringState.Done, plan.book.firings.single().state)
    }

    @Test
    fun knownFiringsOlderThanADay_AreDone() {
        val copy = copyWith(time("a", "r1", "2026-11-20T10:00:00Z"))
        val book = Firings.plan(copy, FiringBook(), emptySet(), now).book
        val showing = book.copy(
            firings = book.firings.map { it.copy(state = FiringState.Showing) },
        )

        val nextDay = Firings.plan(copy, showing, emptySet(), now + 21 * hour)
        val later = Firings.plan(copy, showing, emptySet(), now + 23 * hour)

        assertEquals(FiringState.Showing, nextDay.book.firings.single().state)
        assertEquals(FiringState.Done, later.book.firings.single().state)
    }

    @Test
    fun theBookIsSavedAndLoaded() {
        val dir = java.nio.file.Files.createTempDirectory("nudge").toFile()
        val store = FiringStore(dir.resolve("firings.json"))
        val copy = copyWith(time("a", "r1", "2026-11-20T19:00:00Z"))
        val book = Firings.plan(copy, FiringBook(), emptySet(), now).book

        assertEquals(FiringBook(), store.load())
        store.save(book)
        assertEquals(book, store.load())
        dir.deleteRecursively()
    }

    @Test
    fun completeQueue_KeepsOnePerItem_AndForgetsBySentKey() {
        val dir = java.nio.file.Files.createTempDirectory("nudge").toFile()
        val queue = CompleteQueue(dir.resolve("completes.json"), server)

        queue.add(PendingComplete("a", "2026-11-20"))
        queue.add(PendingComplete("a", "2026-11-20"))
        queue.add(PendingComplete("b", null))

        assertEquals(setOf("a", "b"), queue.itemIds())
        queue.remove(queue.load().first { it.itemId == "a" }.key)
        assertEquals(setOf("b"), queue.itemIds())
        dir.deleteRecursively()
    }

    @Test
    fun completeQueue_KeepsEachServersCompletionsApart() {
        val dir = java.nio.file.Files.createTempDirectory("nudge").toFile()
        val file = dir.resolve("completes.json")
        val first = CompleteQueue(file, server)
        val other = CompleteQueue(file, "https://other.example.com")

        first.add(PendingComplete("a", null))
        other.add(PendingComplete("a", null))
        other.remove(other.load().single().key)

        assertEquals(setOf("a"), first.itemIds())
        assertEquals(server, first.load().single().server)
        assertTrue(other.load().isEmpty())
        dir.deleteRecursively()
    }

    private val server = "https://nudge.example.com"
}
