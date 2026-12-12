package nudge.android

import java.time.LocalDate
import org.junit.Assert.assertEquals
import org.junit.Test

class ListsTest {
    private val today = LocalDate.parse("2026-11-20")

    private fun copyOf(vararg items: ItemView) = LocalCopy(
        cursor = 1,
        timeZone = "America/New_York",
        items = items.toList(),
        reminderTimes = emptyList(),
        projects = emptyList(),
        contexts = emptyList(),
    )

    @Test
    fun today_HasOverdueAndToday_ByDateThenTime() {
        val copy = copyOf(
            Fixtures.item("1", "Tomorrow", due = "2026-11-21"),
            Fixtures.item("2", "Today late", due = "2026-11-20", time = "18:00:00"),
            Fixtures.item("3", "Overdue", due = "2026-11-18"),
            Fixtures.item("4", "Today early", due = "2026-11-20", time = "08:00:00"),
            Fixtures.item("5", "Undated"),
        )

        assertEquals(
            listOf("Overdue", "Today early", "Today late"),
            Lists.today(copy, today).map { it.title },
        )
    }

    @Test
    fun today_LeavesOutDeferredAndSomeday() {
        val copy = copyOf(
            Fixtures.item("1", "Due", due = "2026-11-20"),
            Fixtures.item(
                "2",
                "Deferred",
                due = "2026-11-20",
                deferUntil = "2026-11-22",
            ),
            Fixtures.item(
                "3",
                "Deferred to today",
                due = "2026-11-19",
                deferUntil = "2026-11-20",
            ),
            Fixtures.item(
                "4",
                "Maybe",
                due = "2026-11-20",
                list = "someday",
            ),
        )

        assertEquals(
            listOf("Deferred to today", "Due"),
            Lists.today(copy, today).map { it.title },
        )
    }

    @Test
    fun nextActions_LeaveOutDeferredAndOtherLists() {
        val copy = copyOf(
            Fixtures.item("1", "Paint"),
            Fixtures.item("2", "Later", deferUntil = "2026-11-25"),
            Fixtures.item("3", "Now", deferUntil = "2026-11-20"),
            Fixtures.item("4", "Capture", list = "inbox"),
        )

        assertEquals(
            listOf("Now", "Paint"),
            Lists.nextActions(copy, today).map { it.title },
        )
        assertEquals(listOf("Capture"), Lists.inbox(copy).map { it.title })
    }

    @Test
    fun itemsBeingCompleted_AreLeftOut() {
        val copy = copyOf(
            Fixtures.item("1", "Done here", list = "inbox", due = "2026-11-20"),
            Fixtures.item("2", "Still open", list = "inbox", due = "2026-11-20"),
        )

        assertEquals(
            listOf("Still open"),
            Lists.today(copy, today, setOf("1")).map { it.title },
        )
        assertEquals(
            listOf("Still open"),
            Lists.inbox(copy, setOf("1")).map { it.title },
        )
    }

    @Test
    fun dueWords() {
        assertEquals("Today 14:30", Words.due(DueView("2026-11-20", "14:30:00"), today))
        assertEquals("Tomorrow", Words.due(DueView("2026-11-21"), today))
        assertEquals("Wed 25 Nov", Words.due(DueView("2026-11-25"), today))
    }
}
