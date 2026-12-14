package nudge.android

import java.nio.file.Files
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class LocalCopyTest {
    private val plants = "0199a000-0000-7000-8000-000000000001"
    private val compost = "0199a000-0000-7000-8000-000000000002"

    @Test
    fun fullAnswer_IsReadWithEveryField() {
        val copy = LocalCopy.of(Fixtures.full())

        assertEquals(12L, copy.cursor)
        assertEquals(638700000000000000L, copy.cursorCheck)
        assertEquals("America/New_York", copy.timeZone)
        assertEquals(listOf(plants, compost), copy.items.map { it.id })
        assertEquals("14:30:00", copy.items[0].due?.time)
        assertEquals(-30, copy.items[0].reminders[0].offsetMinutes)
        assertEquals("2026-11-20T19:00:00Z", copy.reminderTimes[0].fireAt)
        assertEquals("Garden", copy.projects.single().name)
    }

    @Test
    fun delta_ReplacesSentItemsAndKeepsTheRest() {
        val copy = LocalCopy.of(Fixtures.full())
        val renamed = copy.items[1].copy(title = "Buy more compost")

        val next = copy.apply(
            Fixtures.delta(13, cursorCheck = 7, items = listOf(renamed)),
        )

        assertEquals(13L, next.cursor)
        assertEquals(7L, next.cursorCheck)
        assertEquals(
            setOf("Water the plants", "Buy more compost"),
            next.items.map { it.title }.toSet(),
        )
        assertEquals(1, next.reminderTimes.size)
    }

    @Test
    fun delta_DropsGoneItemsWithTheirReminderTimes() {
        val copy = LocalCopy.of(Fixtures.full())

        val next = copy.apply(Fixtures.delta(13, itemsGone = listOf(plants)))

        assertEquals(listOf(compost), next.items.map { it.id })
        assertEquals(emptyList<ReminderTime>(), next.reminderTimes)
    }

    @Test
    fun delta_ReplacesTheReminderTimesOfASentItem() {
        val copy = LocalCopy.of(Fixtures.full())
        val moved = ReminderTime(
            plants,
            "0199a000-0000-7000-8000-0000000000r1",
            "2026-11-27T19:00:00Z",
        )

        val next = copy.apply(
            Fixtures.delta(
                13,
                items = listOf(copy.items[0]),
                reminderTimes = listOf(moved),
            ),
        )

        assertEquals(listOf(moved), next.reminderTimes)
    }

    @Test
    fun delta_ItemWhoseRemindersAreAllGone_LosesItsTimes() {
        val copy = LocalCopy.of(Fixtures.full())
        val quiet = copy.items[0].copy(reminders = emptyList())

        val next = copy.apply(Fixtures.delta(13, items = listOf(quiet)))

        assertEquals(emptyList<ReminderTime>(), next.reminderTimes)
    }

    @Test
    fun delta_ProjectsAreReplacedAndDropped() {
        val copy = LocalCopy.of(Fixtures.full())
        val shed = ProjectView("0199a000-0000-7000-8000-0000000000a2", "Shed")

        val next = copy.apply(
            Fixtures.delta(
                13,
                projects = listOf(shed),
                projectsGone = listOf("0199a000-0000-7000-8000-0000000000a1"),
            ),
        )

        assertEquals(listOf("Shed"), next.projects.map { it.name })
    }

    @Test
    fun fullAnswer_ReplacesEverything() {
        val copy = LocalCopy.of(Fixtures.full())
        val answer = Fixtures.delta(3).copy(
            full = true,
            items = listOf(Fixtures.item("x", "Only this")),
        )

        val next = copy.apply(answer)

        assertEquals(listOf("Only this"), next.items.map { it.title })
        assertEquals(emptyList<ProjectView>(), next.projects)
        assertEquals(3L, next.cursor)
    }

    @Test
    fun store_SavesAndLoads_AndForgetsAnUnreadableFile() {
        val dir = Files.createTempDirectory("nudge").toFile()
        val file = dir.resolve("copy.json")
        val store = CopyStore(file)
        val copy = LocalCopy.of(Fixtures.full())

        assertNull(store.load())
        store.save(copy)
        assertEquals(copy, store.load())
        store.save(copy.copy(cursor = 99))
        assertEquals(99L, store.load()?.cursor)

        file.writeText("{ not json")
        assertNull(store.load())
        dir.deleteRecursively()
    }
}
