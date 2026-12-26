package nudge.android

import java.time.LocalDate
import java.time.ZoneId
import java.time.ZonedDateTime
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class FeedbackTest {
    private val today = LocalDate.of(2026, 12, 26)
    private val zone = ZoneId.of("America/New_York")

    @Test
    fun completed_NamesTheNextDateOfARepeatingItem() {
        assertEquals("Completed: Buy milk", Feedback.completed("Buy milk", null, today))
        assertEquals(
            "Completed: Bins out. Next: Sat 2 Jan 2027 at 07:00",
            Feedback.completed("Bins out", DueView("2027-01-02", "07:00:00"), today),
        )
    }

    @Test
    fun moved_SaysWhereOrWhyNot() {
        val change = PendingReschedule("a", date = "2026-12-27")
        assertEquals(
            "Rescheduled to Tomorrow, Sun 27 Dec",
            Feedback.moved(Rescheduled.Moved(change, DueView("2026-12-27")), today),
        )
        assertEquals(
            "Rescheduled to the next time it repeats",
            Feedback.moved(Rescheduled.Moved(change, null), today),
        )
        assertTrue(Feedback.moved(Rescheduled.LastTime, today).contains("Pick a date"))
        assertTrue(Feedback.moved(Rescheduled.Failed, today).startsWith("Could not"))
    }

    @Test
    fun saved_NamesANewDueDateOnly() {
        val due = DueView("2026-12-26")
        assertEquals("Nothing was changed.", Feedback.saved(false, due, due, today))
        assertEquals("Saved.", Feedback.saved(true, due, due, today))
        assertEquals(
            "Saved. Due Mon 28 Dec.",
            Feedback.saved(true, due, DueView("2026-12-28"), today),
        )
        assertEquals(
            "Saved. It has no due date now.",
            Feedback.saved(true, due, null, today),
        )
    }

    @Test
    fun snoozed_SaysUntilWhen() {
        val until = ZonedDateTime.of(2026, 12, 26, 14, 30, 12, 345_000_000, zone)
        val notice = Feedback.snoozed(until, today, rings = true)
        assertEquals("Snoozed", notice.heading)
        assertEquals("Until Today, Sat 26 Dec at 14:30", notice.date)
        assertTrue(notice.closes)
    }

    @Test
    fun snoozed_StaysOpenWhenItWillNotRingOrFailed() {
        val until = ZonedDateTime.of(2026, 12, 26, 14, 30, 0, 0, zone)
        val quiet = Feedback.snoozed(until, today, rings = false)
        assertFalse(quiet.closes)
        assertTrue(quiet.note.contains("Health"))
        val failed = Feedback.snoozed(null, today, rings = true)
        assertEquals("Not snoozed", failed.heading)
        assertNull(failed.date)
        assertFalse(failed.closes)
    }
}
