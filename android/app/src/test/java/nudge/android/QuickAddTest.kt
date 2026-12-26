package nudge.android

import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.input.TextFieldValue
import java.time.LocalDate
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** The new item a quick-add line makes. Invented data. */
class QuickAddTest {
    private val today = LocalDate.parse("2026-11-23")
    private val projects = listOf(CaptureName("p", "Home"))
    private val contexts = listOf(CaptureName("c", "phone"))

    private fun read(text: String) = CaptureText.read(text, today, projects, contexts)

    @Test
    fun aProject_MakesANextActionWithEverythingRead() {
        val item = QuickAdd.newItem(read("call mom tomorrow #Home @phone p1 {friday}"), null)

        assertEquals("call mom", item.title)
        assertEquals("nextAction", item.list)
        assertEquals("2026-11-24", item.due!!.date)
        assertEquals("p", item.projectId)
        assertEquals(listOf("c"), item.contextIds)
        assertEquals("high", item.priority)
        assertEquals("2026-11-27", item.deadline)
    }

    @Test
    fun noDateWords_TakeTheChosenDay_AndStayInTheInbox() {
        val item = QuickAdd.newItem(read("buy milk"), today)

        assertEquals("inbox", item.list)
        assertEquals("2026-11-23", item.due!!.date)
        assertNull(item.projectId)
        assertNull(item.contextIds)
        assertNull(item.priority)
    }

    @Test
    fun addedFromAProject_GoesIntoItWithNoDate() {
        val item = QuickAdd.newItem(read("milk"), null, CaptureName("g", "Grocery"))

        assertEquals("milk", item.title)
        assertEquals("g", item.projectId)
        // As a capture on a project's page of the web app does.
        assertEquals("nextAction", item.list)
        assertNull(item.due)
    }

    @Test
    fun aProjectNamedInTheLine_WinsOverTheOneAddedFrom() {
        val item = QuickAdd.newItem(read("soap #Home"), null, CaptureName("g", "Grocery"))

        assertEquals("p", item.projectId)
    }

    @Test
    fun aRepeat_IsSentAsOne_AndTheChosenDayIsNotUsed() {
        val item = QuickAdd.newItem(read("every friday take out trash"), today)

        assertNull(item.due)
        assertEquals("FREQ=WEEKLY;BYDAY=FR", item.repeat!!.rule)
        assertEquals("2026-11-27", item.repeat!!.start)
        // The server requires the mode, so it is always in the JSON.
        val json = NudgeJson.encodeToString(NewItem.serializer(), item)
        assertTrue(json, json.contains("\"mode\":\"fixedSchedule\""))
    }

    @Test
    fun added_SaysWhereItWentAndWhen() {
        fun said(line: String, chosen: LocalDate? = null, into: CaptureName? = null): String {
            val captured = read(line)
            return QuickAdd.added(QuickAdd.newItem(captured, chosen, into), captured, into, today)
        }
        assertEquals("Added to Inbox: milk", said("milk"))
        assertEquals("Added to Grocery: milk", said("milk", into = CaptureName("g", "Grocery")))
        assertEquals("Added to Home: soap", said("soap #Home", into = CaptureName("g", "Grocery")))
        assertEquals(
            "Added to Inbox: call, due ${Words.movedTo(DueView(today.toString()), today)}",
            said("call", chosen = today),
        )
    }

    @Test
    fun choose_PutsTheNameAndASpace() {
        val value = TextFieldValue("call #ho", TextRange(8))
        val typed = CaptureText.typedName(value.text, 8, projects, contexts)!!

        val chosen = QuickAdd.choose(value, typed, projects[0])

        assertEquals("call #Home ", chosen.text)
        assertEquals(TextRange(11), chosen.selection)
    }

    @Test
    fun choose_InsideANameWithASpace_ReplacesAllOfIt() {
        val names = listOf(CaptureName("r", "Home Repairs"))
        val value = TextFieldValue("call #Home Repairs now", TextRange(7))
        val typed = CaptureText.typedName(value.text, 7, names, contexts)!!

        val chosen = QuickAdd.choose(value, typed, names[0])

        assertEquals("call #Home Repairs now", chosen.text)
    }

    @Test
    fun choose_AnotherNameInsideOne_ReplacesTheWholeOldName() {
        val names = listOf(
            CaptureName("r", "Home Repairs"),
            CaptureName("o", "Home Office"),
        )
        val value = TextFieldValue("call #Home Repairs now", TextRange(7))
        val typed = CaptureText.typedName(value.text, 7, names, contexts)!!

        val chosen = QuickAdd.choose(value, typed, names[1])

        assertEquals("call #Home Office now", chosen.text)
    }
}
