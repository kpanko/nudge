package nudge.android

import java.time.LocalDate
import java.time.LocalTime
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.assertFalse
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
    fun theDeadline_IsSet_AndCleared_InTheEdit() {
        val day = LocalDate.parse("2026-11-27")
        val with = item.copy(deadline = "2026-11-27")
        val set = Edits.of(item, ItemDraft.of(item).copy(deadline = day))
        val clear = Edits.of(with, ItemDraft.of(with).copy(deadline = null))

        assertEquals(listOf("""edit {"deadline":"2026-11-27"}"""), describe(set))
        assertEquals(listOf("""edit {"deadline":null}"""), describe(clear))
        assertEquals("2026-11-27", show(item, set).copy.items.single().deadline)
        assertNull(show(with, clear).copy.items.single().deadline)
        // An edit of something else leaves it.
        val other = Edits.of(with, ItemDraft.of(with).copy(notes = "Two bags"))
        assertEquals("2026-11-27", show(with, other).copy.items.single().deadline)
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

    private val weekly = RepeatDraft("FREQ=WEEKLY;BYDAY=FR", "fixedSchedule")
    private val repeating = item.copy(
        repeat = RepeatView("FREQ=WEEKLY;BYDAY=FR", "fixedSchedule", "2026-11-20", "2026-11-20"),
        reminders = listOf(ReminderView("r1", offsetMinutes = -30)),
    )

    private fun show(from: ItemView, changes: List<PendingChange>): Overlaid =
        Overlay.apply(
            copy().copy(
                items = listOf(from),
                nextOccurrences = listOf(NextOccurrence("a", "2026-11-13", "2026-11-26", "2026-11-27")),
            ),
            changes,
            today,
        )

    // The rule starts from the due date, so a new date goes first.
    @Test
    fun aNewDateAndRule_GoInThatOrder_AndMoveToTheRulesFirstDay() {
        val draft = ItemDraft.of(item).copy(
            due = LocalDate.parse("2026-11-21"),
            repeat = weekly,
        )
        val changes = Edits.of(item, draft)

        assertEquals(
            listOf(
                "due 2026-11-21 09:00:00",
                """repeat {"rule":"FREQ=WEEKLY;BYDAY=FR","mode":"fixedSchedule"}""",
            ),
            describe(changes),
        )
        val shown = show(item, changes)
        val moved = shown.copy.items.single()
        assertEquals(DueView("2026-11-27", "09:00:00"), moved.due)
        assertEquals("2026-11-27", moved.repeat!!.occurrence)
        // The next dates were not for this rule.
        assertTrue(shown.copy.nextOccurrences.isEmpty())
        // Shown again on a copy that has both, nothing moves back.
        assertEquals(moved, show(moved, changes).copy.items.single())
    }

    @Test
    fun aNewRule_OnARepeatingItem_IsOneChange() {
        val draft = ItemDraft.of(repeating).copy(repeat = weekly.copy(mode = "afterCompletion"))
        val changes = Edits.of(repeating, draft)

        assertEquals(
            listOf("""repeat {"rule":"FREQ=WEEKLY;BYDAY=FR","mode":"afterCompletion"}"""),
            describe(changes),
        )
        assertEquals("afterCompletion", show(repeating, changes).copy.items.single().repeat!!.mode)
    }

    @Test
    fun stoppingARepeat_ComesAfterANewDate_AndBeforeTakingItAway() {
        val once = ItemDraft.of(repeating).copy(repeat = null)
        val moved = once.copy(due = LocalDate.parse("2026-11-21"))

        assertEquals(listOf("stopRepeat"), describe(Edits.of(repeating, once)))
        assertEquals(
            listOf("due 2026-11-21 09:00:00", "stopRepeat"),
            describe(Edits.of(repeating, moved)),
        )
        val cleared = Edits.of(repeating, once.copy(due = null))
        assertEquals(listOf("stopRepeat", "clearDue"), describe(cleared))
        val shown = show(repeating, cleared).copy.items.single()
        assertNull(shown.repeat)
        assertNull(shown.due)
    }

    @Test
    fun reminders_AreAddedAndRemoved_AndTheirTimesFollow() {
        val draft = ItemDraft.of(repeating)
            .copy(reminders = listOf(ReminderView("r2", offsetMinutes = 0)))
        val changes = Edits.of(repeating, draft)

        assertEquals(
            listOf("removeReminder r1", """addReminder {"id":"r2","offsetMinutes":0}"""),
            describe(changes),
        )
        val shown = show(repeating, changes).copy
        assertEquals(draft.reminders, shown.items.single().reminders)
        // 09:00 in New York.
        assertEquals(
            listOf(ReminderTime("a", "r2", "2026-11-20T14:00:00Z")),
            shown.reminderTimes,
        )
        // Shown again on a copy that has them, there is one still.
        assertEquals(draft.reminders, show(shown.items.single(), changes).copy.items.single().reminders)
    }

    // A sync that began before two rules were sent leaves both in the
    // queue on a copy that has the second.
    @Test
    fun rulesTheCopyHasPassed_AreNotShownAgain() {
        val monday = weekly.copy(rule = "FREQ=WEEKLY;BYDAY=MO")
        val rules = listOf(weekly, monday).map {
            PendingChange(
                ChangeRow.REPEAT,
                "a",
                json = NudgeJson.encodeToString(RepeatDraft.serializer(), it),
                sent = true,
            )
        }
        val synced = item.copy(
            due = DueView("2026-11-30"),
            repeat = RepeatView(monday.rule, monday.mode, "2026-11-27", "2026-11-30"),
        )

        assertEquals(synced, show(synced, rules).copy.items.single())
    }

    @Test
    fun aRuleBehindARefusedDate_RestsOnIt() {
        val draft = ItemDraft.of(item).copy(due = LocalDate.parse("2026-11-21"), repeat = weekly)
        val changes = Edits.of(item, draft)
        val other = PendingChange(ChangeRow.REPEAT, "b")
        val (move, rule) = changes

        assertEquals(listOf(rule), Edits.restingOn(move, changes + other))
        assertTrue(Edits.restingOn(rule, changes).isEmpty())
        assertTrue(Edits.restingOn(move, listOf(rule, move)).isEmpty())
    }

    @Test
    fun draft_DiffersOnlyWhenSomethingWouldBeLost() {
        val opened = ItemDraft.of(
            Fixtures.item("a", "Item a").copy(contextIds = listOf("x", "y")),
        )

        assertFalse(opened.differsFrom(opened))
        assertFalse(opened.copy(contextIds = listOf("y", "x")).differsFrom(opened))
        assertTrue(opened.copy(contextIds = listOf("x")).differsFrom(opened))
        assertTrue(opened.copy(title = "").differsFrom(opened))
    }

    @Test
    fun aNewTime_AloneOrWithTheDate_GoesWithTheDate() {
        val at = ItemDraft.of(item).copy(time = LocalTime.of(14, 30))
        assertEquals(listOf("due 2026-11-20 14:30:00"), describe(Edits.of(item, at)))

        val both = at.copy(due = LocalDate.parse("2026-11-21"))
        assertEquals(listOf("due 2026-11-21 14:30:00"), describe(Edits.of(item, both)))
    }

    @Test
    fun theTimeTakenAway_KeepsTheDate_AndTheOverlayShowsIt() {
        val changes = Edits.of(item, ItemDraft.of(item).copy(time = null))

        assertEquals(listOf("due 2026-11-20"), describe(changes))
        val shown = Overlay.apply(copy(), changes, today).copy.items.single()
        assertEquals(DueView("2026-11-20"), shown.due)
    }

    @Test
    fun aTimeWithNoDate_IsNoChange() {
        val undated = item.copy(due = null)
        val draft = ItemDraft.of(undated).copy(time = LocalTime.of(9, 0))

        assertTrue(Edits.of(undated, draft).isEmpty())
    }

    @Test
    fun aNewTime_OfARepeatingItem_NamesItsOccurrence() {
        val weekly = item.copy(
            repeat = RepeatView("FREQ=WEEKLY", "fixedSchedule", "2026-11-20", "2026-11-20"),
        )
        val draft = ItemDraft.of(weekly).copy(time = LocalTime.of(8, 0))

        val change = Edits.of(weekly, draft).single()

        assertEquals(ChangeRow.DUE, change.kind)
        assertEquals("2026-11-20", change.occurrence)
        assertEquals("08:00:00", change.time)
    }

    @Test
    fun thePriority_IsSetInTheEdit_AndShown() {
        val changes = Edits.of(item, ItemDraft.of(item).copy(priority = "high"))

        assertEquals(listOf("""edit {"priority":"high"}"""), describe(changes))
        val shown = Overlay.apply(copy(), changes, today).copy.items.single()
        assertEquals("high", shown.priority)
    }
}
