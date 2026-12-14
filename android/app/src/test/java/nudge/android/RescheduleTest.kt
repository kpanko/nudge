package nudge.android

import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.time.ZonedDateTime
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class RescheduleTest {
    private val zone = ZoneId.of("America/New_York")

    // A Tuesday morning.
    private val now = ZonedDateTime.of(2026, 12, 15, 7, 0, 0, 0, zone)

    @Test
    fun snoozeUntil_ALaterTimeToday_IsToday() {
        val until = ReminderChoices.snoozeUntil(LocalTime.of(17, 0), now)

        assertEquals(ZonedDateTime.of(2026, 12, 15, 17, 0, 0, 0, zone), until)
    }

    @Test
    fun snoozeUntil_ATimeThatHasPassed_IsTomorrow() {
        val until = ReminderChoices.snoozeUntil(LocalTime.of(6, 30), now)

        assertEquals(ZonedDateTime.of(2026, 12, 16, 6, 30, 0, 0, zone), until)
    }

    @Test
    fun reschedules_OfferTomorrow_AWeekAfterTheDueDate_AndNextMonday() {
        val today = now.toLocalDate()

        val days = ReminderChoices.reschedules(today, today).map { it.value }

        assertEquals(
            listOf(
                LocalDate.of(2026, 12, 16),
                LocalDate.of(2026, 12, 22),
                LocalDate.of(2026, 12, 21),
            ),
            days,
        )
    }

    @Test
    fun reschedules_AWeekAfterALongOverdueDate_IsAWeekFromToday() {
        val today = now.toLocalDate()

        val days = ReminderChoices
            .reschedules(LocalDate.of(2026, 11, 1), today)
            .map { it.value }

        assertTrue(LocalDate.of(2026, 12, 22) in days)
    }

    @Test
    fun reschedules_OnASunday_OfferMondayOnce() {
        val sunday = LocalDate.of(2026, 12, 20)

        val days = ReminderChoices.reschedules(null, sunday).map { it.value }

        assertEquals(days.distinct(), days)
        assertEquals(LocalDate.of(2026, 12, 21), days.first())
        assertEquals(2, days.size)
    }

    @Test
    fun queue_KeepsTheLatestPerItem_AndEachServerApart() {
        val dir = java.nio.file.Files.createTempDirectory("nudge").toFile()
        val file = dir.resolve("reschedules.json")
        val queue = RescheduleQueue(file, server)
        val other = RescheduleQueue(file, "https://other.example.com")

        queue.add(PendingReschedule("a", date = "2026-12-21"))
        queue.add(PendingReschedule("a", skip = "2026-12-15"))
        queue.add(PendingReschedule("b", date = "2026-12-16"))
        other.add(PendingReschedule("a", date = "2026-12-30"))

        assertEquals(setOf("a", "b"), queue.itemIds())
        assertEquals("2026-12-15", queue.load().single { it.itemId == "a" }.skip)
        queue.remove(queue.load().single { it.itemId == "a" }.key)
        assertEquals(setOf("b"), queue.itemIds())
        assertEquals(setOf("a"), other.itemIds())
        dir.deleteRecursively()
    }

    @Test
    fun rescheduleItem_PutsDownEveryFiringOfTheItem_AsAnswered() {
        val copy = copyWith(
            time("a", "r1", "2026-12-15T12:00:00Z"),
            time("a", "r2", "2026-12-15T14:00:00Z"),
            time("b", "r3", "2026-12-15T12:00:00Z"),
        )
        val ms = now.toInstant().toEpochMilli()
        val book = Firings.plan(copy, FiringBook(), emptySet(), ms).book

        val moved = rescheduleItem(book, "a")

        val (a, b) = moved.firings.partition { it.itemId == "a" }
        assertTrue(a.all { it.state == FiringState.Done && it.rescheduled })
        assertFalse(b.single().rescheduled)
        val later = ZonedDateTime.of(2026, 12, 15, 10, 0, 0, 0, zone)
        val missed = missedReminders(
            copy,
            moved,
            emptySet(),
            later.toInstant().toEpochMilli(),
        )
        assertEquals(listOf("b"), missed.map { it.item.id })
    }

    private fun time(item: String, reminder: String, at: String) =
        ReminderTime(item, reminder, at)

    private fun copyWith(vararg times: ReminderTime) = LocalCopy(
        cursor = 1,
        timeZone = "America/New_York",
        items = times.map { Fixtures.item(it.itemId, "Item ${it.itemId}") }
            .distinct(),
        reminderTimes = times.toList(),
        projects = emptyList(),
        contexts = emptyList(),
    )

    private val server = "https://nudge.example.com"
}
