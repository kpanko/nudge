package nudge.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

/** The app icon's projects kept up with a sync. Invented data. */
class ShortcutsTest {
    private val projects = listOf(
        ProjectView("g", "Grocery"),
        ProjectView("h", "Home"),
    )

    @Test
    fun nothingChanged_ChangesNothing() {
        val changes = Shortcuts.changes(mapOf("g" to "Grocery"), projects)

        assertTrue(changes.renamed.isEmpty())
        assertTrue(changes.gone.isEmpty())
    }

    @Test
    fun aRenamedProject_GetsItsNewName() {
        val changes = Shortcuts.changes(
            mapOf("g" to "Shopping", "h" to "Home"),
            projects,
        )

        assertEquals(listOf(ProjectView("g", "Grocery")), changes.renamed)
        assertTrue(changes.gone.isEmpty())
    }

    @Test
    fun aDeletedProject_IsGone() {
        val changes = Shortcuts.changes(mapOf("x" to "Old", "h" to "Home"), projects)

        assertEquals(setOf("x"), changes.gone)
        assertTrue(changes.renamed.isEmpty())
    }
}
