package nudge.android

import org.junit.Assert.assertEquals
import org.junit.Test

class RefusalsTest {
    @Test
    fun what_SaysTheChangeInWords() {
        assertEquals(
            "Move to Tue 22 Dec",
            Refusals.what(PendingChange(ChangeRow.DUE, "i", date = "2026-12-22")),
        )
        assertEquals("Complete", Refusals.what(PendingChange(ChangeRow.COMPLETE, "i")))
        assertEquals(
            "Change the checklist setting",
            Refusals.what(PendingChange(ChangeRow.CHECKLIST, "p")),
        )
        assertEquals("Change", Refusals.what(PendingChange("fromANewerApp", "i")))
    }

    @Test
    fun titleOf_ANewItem_ComesFromItsBody() {
        val body = NudgeJson.encodeToString(
            NewItem.serializer(),
            NewItem("item-9", "Buy compost"),
        )

        assertEquals(
            "Buy compost",
            Refusals.titleOf(PendingChange(ChangeRow.CREATE, "item-9", json = body), emptyMap()),
        )
        assertEquals(
            "Water the ferns",
            Refusals.titleOf(
                PendingChange(ChangeRow.EDIT, "item-1"),
                mapOf("item-1" to "Water the ferns"),
            ),
        )
        assertEquals("", Refusals.titleOf(PendingChange(ChangeRow.EDIT, "gone"), emptyMap()))
    }

    @Test
    fun line_PutsTitleChangeAndReasonTogether() {
        assertEquals(
            "Put out the bins: Complete. It may have been completed already.",
            Refusals.line(
                Refusal("Put out the bins", "Complete", "It may have been completed already.", 0),
            ),
        )
        assertEquals(
            "Delete. Not found.",
            Refusals.line(Refusal("", "Delete", "Not found.", 0)),
        )
    }
}
