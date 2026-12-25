package nudge.android

import java.time.LocalDate
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** The phone's changes shown on the copy before the server has
 * them. Invented data; New York, where 14:30 in November is 19:30Z. */
class OverlayTest {
    private val today = LocalDate.parse("2026-11-13")

    private val weekly = Fixtures.item("w", "Water the plants", due = "2026-11-20", time = "14:30:00")
        .copy(
            repeat = RepeatView("FREQ=WEEKLY;BYDAY=FR", "fixedSchedule", "2026-11-20", "2026-11-20"),
            reminders = listOf(
                ReminderView("r1", offsetMinutes = -30),
                ReminderView("r2", at = "2026-11-19T14:00:00Z"),
            ),
        )
    private val once = Fixtures.item("o", "Buy compost", due = "2026-11-13")

    private fun copy(
        next: List<NextOccurrence> = listOf(
            NextOccurrence("w", "2026-11-13", "2026-11-26", "2026-11-27"),
        ),
    ) = LocalCopy(
        cursor = 1,
        timeZone = "America/New_York",
        items = listOf(weekly, once),
        reminderTimes = listOf(
            ReminderTime("w", "r1", "2026-11-20T19:00:00Z"),
            ReminderTime("w", "r2", "2026-11-19T14:00:00Z"),
        ),
        projects = emptyList(),
        contexts = emptyList(),
        nextOccurrences = next,
    )

    private fun complete(item: String, occurrence: String? = null) =
        PendingChange(ChangeRow.COMPLETE, item, occurrence = occurrence)

    private fun item(shown: Overlaid, id: String) = shown.copy.items.find { it.id == id }

    private fun checklist(project: String, on: Boolean) = PendingChange(
        ChangeRow.CHECKLIST,
        project,
        json = NudgeJson.encodeToString(ChecklistBody.serializer(), ChecklistBody(on)),
    )

    @Test
    fun checklist_ChangesThatProjectAlone_TheLastChangeWins() {
        val base = copy().copy(
            projects = listOf(ProjectView("s", "Groceries"), ProjectView("h", "Home")),
        )
        fun shown(vararg changes: PendingChange) =
            Overlay.apply(base, changes.toList(), today).copy.projects.map { it.checklist }

        assertEquals(listOf(true, false), shown(checklist("s", true)))
        assertEquals(listOf(false, false), shown(checklist("s", true), checklist("s", false)))
        assertEquals(listOf(false, false), shown(checklist("gone", true)))
    }

    /** The server reads a field left out as "keep it". */
    @Test
    fun checklistBody_AlwaysNamesTheSetting() {
        assertEquals("""{"checklist":false}""", checklist("s", false).json)
        assertEquals("""{"checklist":true}""", checklist("s", true).json)
    }

    @Test
    fun complete_OfAnItemThatDoesNotRepeat_HidesIt() {
        val shown = Overlay.apply(copy(), listOf(complete("o")), today)

        assertNull(item(shown, "o"))
        assertEquals(setOf("o"), shown.hidden)
    }

    @Test
    fun complete_OfARepeatingItem_MovesItToTheNextDateTheServerSent() {
        val shown = Overlay.apply(copy(), listOf(complete("w", "2026-11-20")), today)

        val moved = item(shown, "w")!!
        assertEquals(DueView("2026-11-27", "14:30:00"), moved.due)
        assertEquals("2026-11-27", moved.repeat!!.occurrence)
        assertTrue(shown.hidden.isEmpty())
        // The relative reminder follows; the fixed one stays.
        assertEquals(
            setOf("r1@2026-11-27T19:00:00Z", "r2@2026-11-19T14:00:00Z"),
            shown.copy.reminderTimes.filter { it.itemId == "w" }
                .map { "${it.reminderId}@${it.fireAt}" }.toSet(),
        )
        // Its next dates were for the occurrence it had.
        assertTrue(shown.copy.nextOccurrences.none { it.itemId == "w" })
    }

    @Test
    fun complete_AlreadyOnTheCopy_ChangesNothing() {
        // The server's answer has it: the item is on the 27th now.
        val synced = Overlay.apply(copy(), listOf(complete("w", "2026-11-20")), today).copy

        val again = Overlay.apply(synced, listOf(complete("w", "2026-11-20")), today)

        assertEquals("2026-11-27", item(again, "w")!!.due!!.date)
    }

    @Test
    fun complete_WithNoNextDateForToday_HidesItUntilTheServerAnswers() {
        val shown = Overlay.apply(
            copy(),
            listOf(complete("w", "2026-11-20")),
            LocalDate.parse("2026-11-27"),
        )

        assertNull(item(shown, "w"))
        assertEquals(setOf("w"), shown.hidden)
        assertTrue(shown.copy.reminderTimes.none { it.itemId == "w" })
    }

    @Test
    fun complete_WhenTheSeriesEnds_HidesIt() {
        val ends = copy(listOf(NextOccurrence("w", "2026-11-13", "2026-11-26", null)))

        val shown = Overlay.apply(ends, listOf(complete("w", "2026-11-20")), today)

        assertNull(item(shown, "w"))
    }

    @Test
    fun skip_MovesOn_AndASkipWithNoLaterOccurrenceChangesNothing() {
        val skip = PendingChange(ChangeRow.SKIP, "w", occurrence = "2026-11-20")

        val moved = Overlay.apply(copy(), listOf(skip), today)
        val ends = Overlay.apply(
            copy(listOf(NextOccurrence("w", "2026-11-13", "2026-11-26", null))),
            listOf(skip),
            today,
        )

        assertEquals("2026-11-27", item(moved, "w")!!.due!!.date)
        assertEquals("2026-11-20", item(ends, "w")!!.due!!.date)
    }

    @Test
    fun due_SetsTheDate_AndTheRelativeReminderFollows() {
        val due = PendingChange(ChangeRow.DUE, "w", date = "2026-11-21", time = "14:30:00")

        val shown = Overlay.apply(copy(), listOf(due), today)

        val moved = item(shown, "w")!!
        assertEquals(DueView("2026-11-21", "14:30:00"), moved.due)
        // Only this occurrence moves; the series stays.
        assertEquals("2026-11-20", moved.repeat!!.occurrence)
        assertTrue(
            shown.copy.reminderTimes.any { it.reminderId == "r1" && it.fireAt == "2026-11-21T19:00:00Z" },
        )
    }

    @Test
    fun changes_ApplyInOrder() {
        val changes = listOf(
            PendingChange(ChangeRow.DUE, "w", date = "2026-11-21", time = "14:30:00"),
            complete("w", "2026-11-20"),
        )

        val shown = Overlay.apply(copy(), changes, today)

        assertEquals("2026-11-27", item(shown, "w")!!.due!!.date)
    }

    @Test
    fun advance_KeepsADeferDateItsDistanceBeforeTheOccurrence() {
        val deferred = weekly.copy(deferUntil = "2026-11-18")
        val late = weekly.copy(deferUntil = "2026-11-21")

        assertEquals("2026-11-25", Overlay.advance(deferred, "2026-11-27").deferUntil)
        assertNull(Overlay.advance(late, "2026-11-27").deferUntil)
    }

    @Test
    fun reminderTimes_InAClockChange_MoveOnByTheGap() {
        // 02:30 on 8 March 2026 does not happen in New York.
        val item = once.copy(
            due = DueView("2026-03-08", "02:30:00"),
            reminders = listOf(ReminderView("r", offsetMinutes = 0)),
        )

        val times = Overlay.reminderTimes(item, zoneOf("America/New_York"))

        // 03:30 EDT.
        assertEquals("2026-03-08T07:30:00Z", times.single().fireAt)
    }

    @Test
    fun create_AddsTheItem_AndLaterChangesToItApply() {
        val made = NewItem("n", "Rake the leaves", due = DueView("2026-11-13"))
        val changes = listOf(
            PendingChange(
                ChangeRow.CREATE,
                "n",
                json = NudgeJson.encodeToString(NewItem.serializer(), made),
            ),
            PendingChange(ChangeRow.DUE, "n", date = "2026-11-14"),
        )

        val shown = Overlay.apply(copy(), changes, today)

        val item = item(shown, "n")!!
        assertEquals("Rake the leaves", item.title)
        assertEquals("inbox", item.list)
        assertEquals("2026-11-14", item.due!!.date)
    }

    // A quick add's project, contexts, priority and repeat show at
    // once, the repeat's first day as the due date.
    @Test
    fun create_ShowsWhatTheQuickAddRead() {
        val made = NewItem(
            "n",
            "Take out trash",
            list = "nextAction",
            priority = "high",
            projectId = "p",
            contextIds = listOf("c"),
            deadline = "2026-11-27",
            repeat = NewRepeat(rule = "FREQ=WEEKLY;BYDAY=FR", mode = "fixedSchedule", start = "2026-11-13"),
        )
        val create = PendingChange(
            ChangeRow.CREATE,
            "n",
            json = NudgeJson.encodeToString(NewItem.serializer(), made),
        )

        val item = item(Overlay.apply(copy(), listOf(create), today), "n")!!

        assertEquals("nextAction", item.list)
        assertEquals("high", item.priority)
        assertEquals("p", item.projectId)
        assertEquals(listOf("c"), item.contextIds)
        assertEquals("2026-11-27", item.deadline)
        assertEquals("2026-11-13", item.due!!.date)
        assertEquals("2026-11-13", item.repeat!!.occurrence)
    }

    @Test
    fun create_AlreadyOnTheCopy_IsNotAddedTwice() {
        val synced = copy().copy(items = copy().items + Fixtures.item("n", "Rake", list = "inbox"))
        val create = PendingChange(
            ChangeRow.CREATE,
            "n",
            json = NudgeJson.encodeToString(NewItem.serializer(), NewItem("n", "Rake")),
        )

        val shown = Overlay.apply(synced, listOf(create), today)

        assertEquals(1, shown.copy.items.count { it.id == "n" })
    }

    @Test
    fun localCopy_KeepsNextDatesOfItemsNotSent_AndTakesTheNewOnes() {
        val delta = Fixtures.delta(cursor = 2, items = listOf(once))
            .copy(nextOccurrences = listOf(NextOccurrence("o", "2026-11-13", "2026-11-26", "2026-11-14")))

        val after = copy().apply(delta)

        assertEquals(setOf("w", "o"), after.nextOccurrences.map { it.itemId }.toSet())
    }

    @Test
    fun aNewDate_ForAnOccurrenceTheCopyHasPassed_IsNotShownAgain() {
        // The server has the move and the completion: the item is on
        // the 27th, and the move was for the 20th.
        val synced = Overlay.apply(copy(), listOf(complete("w", "2026-11-20")), today).copy
        val move = PendingChange(
            ChangeRow.DUE,
            "w",
            occurrence = "2026-11-20",
            date = "2026-11-21",
            sent = true,
        )

        val again = Overlay.apply(synced, listOf(move, complete("w", "2026-11-20")), today)

        assertEquals("2026-11-27", item(again, "w")!!.due!!.date)
    }

    @Test
    fun aSentCompletion_IsPlacedByTheDayItWasSent() {
        val runs = listOf(
            NextOccurrence("w", "2026-11-13", "2026-11-13", "2026-11-27"),
            NextOccurrence("w", "2026-11-14", "2026-11-26", "2026-12-04"),
        )
        val sent = complete("w", "2026-11-20").copy(sent = true, date = "2026-11-13")
        val later = today.plusDays(1)

        val shown = Overlay.apply(copy(runs), listOf(sent), later)
        val waiting = Overlay.apply(copy(runs), listOf(complete("w", "2026-11-20")), later)

        assertEquals("2026-11-27", item(shown, "w")!!.due!!.date)
        assertEquals("2026-12-04", item(waiting, "w")!!.due!!.date)
    }

    @Test
    fun aNewDate_WithNoOccurrence_IsNotShownAgainOnceTheCopyHasPassedIt() {
        // Taken in from an older version, so it names no occurrence.
        val synced = Overlay.apply(copy(), listOf(complete("w", "2026-11-20")), today).copy
        val move = PendingChange(ChangeRow.DUE, "w", date = "2026-11-21", sent = true)
        val done = complete("w", "2026-11-20").copy(sent = true)

        val again = Overlay.apply(synced, listOf(move, done), today)
        val waiting = Overlay.apply(copy(), listOf(move), today)

        assertEquals("2026-11-27", item(again, "w")!!.due!!.date)
        assertEquals("2026-11-21", item(waiting, "w")!!.due!!.date)
    }
}
