package nudge.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

class PendingTest {
    private val weekly = Fixtures.item("a", "Take out the trash").copy(
        due = DueView("2026-12-15", "07:00:00"),
        repeat = RepeatView(
            rule = "FREQ=WEEKLY;BYDAY=TU",
            mode = "fixedSchedule",
            start = "2026-12-01",
            occurrence = "2026-12-15",
        ),
        deferUntil = "2026-12-14",
    )
    private val oneOff = Fixtures.item("b", "Buy a ladder")
    private val next = NextView(
        itemId = "a",
        occurrence = "2026-12-15",
        date = "2026-12-22",
        deferUntil = "2026-12-21",
        reminderTimes = listOf(
            NextReminderTime("r1", "2026-12-22T11:30:00Z"),
            NextReminderTime("r2", "2026-12-14T12:00:00Z"),
        ),
    )
    private val copy = LocalCopy(
        cursor = 1,
        timeZone = "America/New_York",
        items = listOf(weekly, oneOff),
        reminderTimes = listOf(
            ReminderTime("a", "r1", "2026-12-15T11:30:00Z"),
            ReminderTime("a", "r2", "2026-12-14T12:00:00Z"),
            ReminderTime("b", "r3", "2026-12-16T15:00:00Z"),
        ),
        projects = emptyList(),
        contexts = emptyList(),
        next = listOf(next),
    )

    private fun moved(pending: Pending) =
        pending.copy.items.single { it.id == "a" }

    @Test
    fun nothingWaiting_LeavesTheCopyAsItIs() {
        val pending = Pending.of(copy, emptyList(), emptyList())

        assertSame(copy, pending.copy)
        assertTrue(pending.completing.isEmpty())
        assertTrue(pending.rescheduling.isEmpty())
    }

    @Test
    fun completedRepeatingItem_MovesOnWithItsNextReminderTimes() {
        val pending = Pending.of(
            copy,
            listOf(PendingComplete("a", "2026-12-15")),
            emptyList(),
        )

        val item = moved(pending)
        assertEquals(DueView("2026-12-22", "07:00:00"), item.due)
        assertEquals("2026-12-22", item.repeat?.occurrence)
        assertEquals("2026-12-21", item.deferUntil)
        assertEquals(
            listOf("2026-12-22T11:30:00Z", "2026-12-14T12:00:00Z"),
            pending.copy.reminderTimes.filter { it.itemId == "a" }.map { it.fireAt },
        )
        assertTrue(pending.completing.isEmpty())
        // What comes after is not known: a second completion does not
        // move it again.
        assertTrue(pending.copy.next.isEmpty())
    }

    @Test
    fun skippedRepeatingItem_MovesOnToo() {
        val pending = Pending.of(
            copy,
            emptyList(),
            listOf(PendingReschedule("a", skip = "2026-12-15")),
        )

        assertEquals("2026-12-22", moved(pending).due?.date)
        assertTrue(pending.rescheduling.isEmpty())
    }

    @Test
    fun completedTwice_IsLeftOut() {
        val pending = Pending.of(
            copy,
            listOf(
                PendingComplete("a", "2026-12-15"),
                PendingComplete("a", "2026-12-22"),
            ),
            emptyList(),
        )

        assertEquals("2026-12-15", moved(pending).due?.date)
        assertEquals(setOf("a"), pending.completing)
    }

    @Test
    fun sent_ForAnOccurrenceTheCopyHasPassed_IsIgnored() {
        // The sync after the send already shows the item moved on.
        val synced = copy.copy(
            items = listOf(
                weekly.copy(
                    due = DueView("2026-12-22", "07:00:00"),
                    repeat = weekly.repeat?.copy(occurrence = "2026-12-22"),
                ),
                oneOff,
            ),
            next = emptyList(),
        )

        val pending = Pending.of(
            synced,
            listOf(PendingComplete("a", "2026-12-15", sentAt = 5)),
            listOf(PendingReschedule("a", skip = "2026-12-15", sentAt = 5)),
        )

        assertSame(synced, pending.copy)
        assertTrue(pending.completing.isEmpty())
        assertTrue(pending.rescheduling.isEmpty())
    }

    @Test
    fun sent_ForThisAndTheNextOccurrence_WithAStaleCopy_IsLeftOut() {
        // Both sent, and the sync after failed: the copy still shows
        // the first.
        val pending = Pending.of(
            copy,
            listOf(
                PendingComplete("a", "2026-12-15", sentAt = 5),
                PendingComplete("a", "2026-12-22", sentAt = 6),
            ),
            emptyList(),
        )

        assertEquals(setOf("a"), pending.completing)
    }

    @Test
    fun oneOffItem_OrAStaleNextDate_IsLeftOutAsBefore() {
        val stale = copy.copy(next = listOf(next.copy(occurrence = "2026-12-08")))

        val oneOffDone = Pending.of(copy, listOf(PendingComplete("b", null)), emptyList())
        val staleDone = Pending.of(stale, listOf(PendingComplete("a", null)), emptyList())

        assertEquals(setOf("b"), oneOffDone.completing)
        assertEquals(setOf("a"), staleDone.completing)
        assertEquals("2026-12-15", moved(staleDone).due?.date)
    }

    @Test
    fun movedToADay_IsLeftAsRescheduling() {
        val pending = Pending.of(
            copy,
            emptyList(),
            listOf(PendingReschedule("a", date = "2026-12-18")),
        )

        assertEquals(setOf("a"), pending.rescheduling)
        assertEquals("2026-12-15", moved(pending).due?.date)
    }

    @Test
    fun theDelta_ReplacesTheNextDatesOfTheItemsItSends() {
        val answer = Fixtures.full().copy(
            full = false,
            items = listOf(weekly),
            reminderTimes = emptyList(),
            projects = emptyList(),
            contexts = emptyList(),
            next = listOf(next.copy(date = "2026-12-29")),
        )

        val applied = copy.apply(answer)

        assertEquals(listOf("2026-12-29"), applied.next.map { it.date })
    }
}
