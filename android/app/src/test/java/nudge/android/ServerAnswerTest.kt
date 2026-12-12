package nudge.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Answers the real server gave (Nudge's verify seed, invented data),
 * kept in test resources: the app must read what the server sends.
 * server-sync-delta.json is the answer after the first item was
 * renamed and then completed.
 */
class ServerAnswerTest {
    private fun read(name: String): SyncView {
        val text = javaClass.classLoader!!.getResource(name)!!.readText()
        return NudgeJson.decodeFromString(SyncView.serializer(), text)
    }

    @Test
    fun fullAnswer_IsRead() {
        val full = read("server-sync-full.json")

        assertTrue(full.full)
        assertEquals(26, full.items.size)
        assertEquals(5, full.reminderTimes.size)
        assertTrue(full.reminderTimes.all { it.fireAt.endsWith("Z") })
        val ids = full.items.map { it.id }.toSet()
        assertTrue(full.reminderTimes.all { it.itemId in ids })
    }

    @Test
    fun deltaAnswer_DropsTheCompletedItem() {
        val full = read("server-sync-full.json")
        val delta = read("server-sync-delta.json")

        val copy = LocalCopy.of(full).apply(delta)

        assertEquals(25, copy.items.size)
        assertTrue(copy.items.none { it.id == delta.itemsGone.single() })
        assertEquals(delta.cursor, copy.cursor)
    }
}
