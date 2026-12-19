package nudge.android

import java.time.LocalDate
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** The editor's changes, and how the copy shows them. Invented data. */
class EditsTest {
    private val item = Fixtures.item("a", "Buy compost", list = "inbox", due = "2026-11-20", time = "09:00:00")
        .copy(projectId = "p1", contextIds = listOf("c1"))
    private val today = LocalDate.parse("2026-11-13")

    private fun copy() = LocalCopy(
        cursor = 1,
        timeZone = "America/New_York",
        items = listOf(item),
        reminderTimes = emptyList(),
        projects = emptyList(),
        contexts = emptyList(),
    )

    private fun describe(changes: List<PendingChange>) =
        changes.map { listOfNotNull(it.kind, it.json, it.date, it.time).joinToString(" ") }

    @Test
    fun nothingChanged_GivesNoChanges() {
        assertTrue(Edits.of(item, ItemDraft.of(item)).isEmpty())
    }

    @Test
    fun everyField_GivesOneEditAndTheRest() {
        val draft = ItemDraft.of(item).copy(
            title = " Buy more compost ",
            notes = "Two bags",
            list = "nextAction",
            projectId = null,
            contextIds = listOf("c2"),
            due = LocalDate.parse("2026-11-21"),
        )

        assertEquals(
            listOf(
                """edit {"title":"Buy more compost","notes":"Two bags","list":"nextAction","projectId":null}""",
                "addContext c2",
                "removeContext c1",
                "due 2026-11-21 09:00:00",
            ),
            describe(Edits.of(item, draft)),
        )
    }

    @Test
    fun clearingTheDate_OfARepeatingItem_IsLeftOut() {
        val repeating = item.copy(repeat = RepeatView("FREQ=DAILY", "fixedSchedule", "2026-11-20", "2026-11-20"))

        val once = Edits.of(item, ItemDraft.of(item).copy(due = null))
        val repeats = Edits.of(repeating, ItemDraft.of(repeating).copy(due = null))

        assertEquals(listOf("clearDue"), describe(once))
        assertTrue(repeats.isEmpty())
    }

    @Test
    fun edits_ShowOnTheCopy() {
        val draft = ItemDraft.of(item).copy(
            title = "Buy more compost",
            projectId = null,
            contextIds = listOf("c2"),
            due = null,
        )

        val shown = Overlay.apply(copy(), Edits.of(item, draft), today).copy.items.single()

        assertEquals("Buy more compost", shown.title)
        assertNull(shown.projectId)
        assertEquals(listOf("c2"), shown.contextIds)
        assertNull(shown.due)
    }

    @Test
    fun delete_HidesTheItem() {
        val shown = Overlay.apply(copy(), listOf(PendingChange(ChangeRow.DELETE, "a")), today)

        assertTrue(shown.copy.items.isEmpty())
        assertEquals(setOf("a"), shown.hidden)
    }
}
