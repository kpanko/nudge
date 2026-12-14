package nudge.android

import java.time.Instant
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

    @Test
    fun snoozeUntil_InTheHourTheClocksGoBack_TakesTheTimeStillAhead() {
        // 01:15 EST, after the clocks went back from 02:00 EDT.
        val late = ZonedDateTime.of(2026, 11, 1, 1, 15, 0, 0, zone)
            .withLaterOffsetAtOverlap()

        val until = ReminderChoices.snoozeUntil(LocalTime.of(1, 30), late)

        assertEquals(late.plusMinutes(15).toInstant(), until.toInstant())
    }

    @Test
    fun snoozeUntil_ATimeSkippedToday_KeepsItsTimeTomorrow() {
        // 02:30 did not exist on 8 March 2026 in New York.
        val morning = ZonedDateTime.of(2026, 3, 8, 4, 0, 0, 0, zone)

        val until = ReminderChoices.snoozeUntil(LocalTime.of(2, 30), morning)

        assertEquals(ZonedDateTime.of(2026, 3, 9, 2, 30, 0, 0, zone), until)
    }

    @Test
    fun plan_WhileARescheduleWaits_KeepsTheItemsFiringsDown() {
        val copy = copyWith(time("a", "r1", "2026-12-16T12:00:00Z"))
        val ms = now.toInstant().toEpochMilli()
        val book = rescheduleItem(
            Firings.plan(copy, FiringBook(), emptySet(), ms).book,
            "a",
        )

        val plan = Firings.plan(copy, book, emptySet(), ms, setOf("a"))

        assertEquals(FiringState.Done, plan.book.firings.single().state)
    }

    // A reminder at a fixed time does not move with the due date, so
    // the server still has it after the reschedule.
    @Test
    fun plan_AfterTheRescheduleWent_SetsAFiringStillToComeAgain() {
        val copy = copyWith(time("a", "r1", "2026-12-16T12:00:00Z"))
        val ms = now.toInstant().toEpochMilli()
        val book = rescheduleItem(
            Firings.plan(copy, FiringBook(), emptySet(), ms).book,
            "a",
        )

        val firing = Firings.plan(copy, book, emptySet(), ms).book
            .firings.single()

        assertEquals(FiringState.Pending, firing.state)
        assertFalse(firing.rescheduled)
        assertEquals(firing.fireAtMs, firing.alarmAtMs)
    }

    @Test
    fun rescheduleRefused_PutsTheAnsweredReminderInMissed() {
        val copy = copyWith(time("a", "r1", "2026-12-15T11:00:00Z"))
        val ms = now.toInstant().toEpochMilli()
        val book = rescheduleItem(
            Firings.plan(copy, FiringBook(), emptySet(), ms).book,
            "a",
        )
        assertTrue(missedReminders(copy, book, emptySet(), ms).isEmpty())

        val refused = rescheduleRefused(book, "a", ms)
        val planned = Firings.plan(copy, refused, emptySet(), ms).book

        assertEquals(
            listOf("a"),
            missedReminders(copy, planned, emptySet(), ms).map { it.item.id },
        )
    }

    @Test
    fun plan_KeepsASnoozeThatEndsMoreThanADayAfterTheFireTime() {
        val copy = copyWith(time("a", "r1", "2026-12-14T14:00:00Z"))
        val fired = Instant.parse("2026-12-14T14:00:00Z").toEpochMilli()
        val until = Instant.parse("2026-12-15T15:00:00Z").toEpochMilli()
        val book = Firings.plan(copy, FiringBook(), emptySet(), fired).book
        val snoozed = book.copy(
            firings = book.firings.map {
                it.copy(alarmAtMs = until, snoozedUntilMs = until, snoozeEndMs = until)
            },
        )
        val afterADay = Instant.parse("2026-12-15T14:30:00Z").toEpochMilli()

        val firing = Firings.plan(copy, snoozed, emptySet(), afterADay).book
            .firings.single()

        assertEquals(FiringState.Pending, firing.state)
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
