package nudge.android

import android.content.ContextWrapper
import androidx.room.Room
import androidx.sqlite.driver.bundled.BundledSQLiteDriver
import java.io.File
import java.nio.file.Files
import java.time.Instant
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * The stores over a real SQLite database, in memory: the bundled
 * SQLite that runs on the JVM, in place of Android's.
 */
class NudgeDbTest {
    private val db = Room.inMemoryDatabaseBuilder(
        // Room keeps it but has no use for it in memory.
        ContextWrapper(null),
        NudgeDb::class.java,
    )
        .setDriver(BundledSQLiteDriver())
        .allowMainThreadQueries()
        .build()
    private val dir: File = Files.createTempDirectory("nudge").toFile()
    private val server = "https://nudge.example.com"
    private val other = "https://other.example.com"
    private val now = Instant.parse("2026-11-20T12:00:00Z").toEpochMilli()

    @After
    fun close() {
        db.close()
        dir.deleteRecursively()
    }

    private fun copy() = LocalCopy.of(Fixtures.full())

    private fun book(): FiringBook {
        val copy = LocalCopy(
            cursor = 1,
            timeZone = "America/New_York",
            items = listOf(Fixtures.item("a", "Item a")),
            reminderTimes = listOf(
                ReminderTime("a", "r1", "2026-11-20T19:00:00Z"),
                ReminderTime("a", "r2", "2026-11-20T20:00:00Z"),
            ),
            projects = emptyList(),
            contexts = emptyList(),
        )
        return Firings.plan(copy, FiringBook(), emptySet(), now).book
    }

    @Test
    fun copy_SavesLoadsAndClears() {
        val store = CopyStore(db)
        val copy = copy()

        assertNull(store.load())
        store.save(copy)
        assertEquals(copy, store.load())
        store.save(copy.copy(cursor = 99, items = copy.items.take(1)))
        assertEquals(99L, store.load()?.cursor)
        assertEquals(copy.items.take(1), store.load()?.items)
        store.clear()
        assertNull(store.load())
    }

    @Test
    fun copy_ThatCannotBeRead_IsForgotten() {
        val store = CopyStore(db)
        db.copy().replace(
            SyncStateRow(cursor = 1, cursorCheck = null, timeZone = "UTC"),
            listOf(CopyRow("item", 0, "{ not json")),
        )

        assertNull(store.load())
    }

    @Test
    fun firings_SaveAndLoad() {
        val store = FiringStore(db)
        val book = book()

        assertEquals(FiringBook(), store.load())
        store.save(book)
        assertEquals(book, store.load())
        store.save(book.copy(firings = book.firings.drop(1)))
        assertEquals(1, store.load().firings.size)
    }

    @Test
    fun completes_KeepOnePerItem_AndForgetBySentKey() {
        val queue = CompleteQueue(db, server)

        queue.add(PendingComplete("a", "2026-11-20"))
        queue.add(PendingComplete("a", "2026-11-20"))
        queue.add(PendingComplete("b", null))

        assertEquals(setOf("a", "b"), queue.itemIds())
        assertEquals(listOf("a", "b"), queue.load().map { it.itemId })
        queue.remove(queue.load().first { it.itemId == "a" }.key)
        assertEquals(setOf("b"), queue.itemIds())
    }

    @Test
    fun completes_KeepEachServerApart() {
        val first = CompleteQueue(db, server)
        val second = CompleteQueue(db, other)

        first.add(PendingComplete("a", null))
        second.add(PendingComplete("a", null))
        second.remove(second.load().single().key)

        assertEquals(setOf("a"), first.itemIds())
        assertEquals(server, first.load().single().server)
        assertTrue(second.load().isEmpty())
    }

    @Test
    fun reschedules_KeepTheLatestDatePerItem_AndEachServerApart() {
        val queue = RescheduleQueue(db, server)
        val second = RescheduleQueue(db, other)

        queue.add(PendingReschedule("a", date = "2026-12-21"))
        queue.add(PendingReschedule("a", date = "2026-12-22"))
        queue.add(PendingReschedule("b", date = "2026-12-16", time = "07:00:00"))
        second.add(PendingReschedule("a", date = "2026-12-30"))

        assertEquals(setOf("a", "b"), queue.itemIds())
        assertEquals("2026-12-22", queue.load().single { it.itemId == "a" }.date)
        assertEquals("07:00:00", queue.load().single { it.itemId == "b" }.time)
        queue.remove(queue.load().single { it.itemId == "a" }.key)
        assertEquals(setOf("b"), queue.itemIds())
        assertEquals(setOf("a"), second.itemIds())
    }

    @Test
    fun skips_AddUp_AndKeepTheirOrderWithOtherChanges() {
        val changes = ChangeQueue(db, server)
        CompleteQueue(db, server).add(PendingComplete("a", "2026-12-14"))
        RescheduleQueue(db, server).add(PendingReschedule("b", skip = "2026-12-15"))
        RescheduleQueue(db, server).add(PendingReschedule("b", skip = "2026-12-16"))
        RescheduleQueue(db, server).add(PendingReschedule("a", date = "2026-12-30"))

        assertEquals(
            listOf("complete a", "skip b", "skip b", "due a"),
            changes.load().map { "${it.kind} ${it.itemId}" },
        )
    }

    @Test
    fun creates_KeepTheirBody_InOrderWithOtherChanges() {
        val changes = ChangeQueue(db, server)
        changes.addCreate(NewItem("n", "Rake the leaves"))
        CompleteQueue(db, server).add(PendingComplete("n", null))

        val loaded = changes.load()

        assertEquals(listOf("create n", "complete n"), loaded.map { "${it.kind} ${it.itemId}" })
        assertEquals(
            NewItem("n", "Rake the leaves"),
            NudgeJson.decodeFromString(NewItem.serializer(), loaded[0].json!!),
        )
    }

    @Test
    fun completes_OfAnotherOccurrence_AreBothKept() {
        val queue = CompleteQueue(db, server)

        queue.add(PendingComplete("a", "2026-12-14"))
        queue.add(PendingComplete("a", "2026-12-14"))
        queue.add(PendingComplete("a", "2026-12-15"))

        assertEquals(
            listOf("2026-12-14", "2026-12-15"),
            queue.load().map { it.occurrence },
        )
    }

    @Test
    fun aKeyAlreadyInTheQueue_Fails_AndChangesNothing() {
        val changes = ChangeQueue(db, server)
        val moves = RescheduleQueue(db, server)
        moves.add(PendingReschedule("a", date = "2026-12-21", key = "k"))
        val before = changes.load()

        assertThrows(Exception::class.java) {
            moves.add(PendingReschedule("a", skip = "2026-12-15", key = "k"))
        }
        assertThrows(Exception::class.java) {
            changes.addAll(
                listOf(
                    PendingChange(ChangeRow.DELETE, "b"),
                    PendingChange(ChangeRow.DELETE, "c", key = "k"),
                ),
            )
        }

        assertEquals(before, changes.load())
    }

    @Test
    fun legacyReschedules_TakenInTwice_KeepTheFilesOrder() {
        val replaced = PendingReschedule("b", date = "2026-12-20", server = server)
        val due = PendingReschedule("b", date = "2026-12-21", server = server)
        val skip = PendingReschedule("b", skip = "2026-12-15", server = server)
        val file = listOf(replaced, due, skip).joinToString(",") {
            NudgeJson.encodeToString(PendingReschedule.serializer(), it)
        }
        repeat(2) {
            write("reschedules.json", """{"reschedules":[$file]}""")
            LegacyFiles.takeIn(dir, db)
        }

        assertEquals(listOf(due, skip), RescheduleQueue(db, server).load())
    }

    @Test
    fun sentChanges_StayUntilRemoved_AndANewDateDoesNotReplaceThem() {
        val changes = ChangeQueue(db, server)
        val reschedules = RescheduleQueue(db, server)
        reschedules.add(PendingReschedule("a", date = "2026-12-21"))
        val first = changes.load().single()

        changes.markSent(first.key, java.time.LocalDate.parse("2026-12-20"))
        reschedules.add(PendingReschedule("a", date = "2026-12-22"))

        assertEquals(listOf(true, false), changes.load().map { it.sent })
        changes.remove(listOf(first.key))
        assertEquals(listOf("2026-12-22"), changes.load().map { it.date })
    }

    @Test
    fun aNewDate_DoesNotReplaceOneMadeBeforeACompletion() {
        val changes = ChangeQueue(db, server)
        val reschedules = RescheduleQueue(db, server)
        reschedules.add(PendingReschedule("a", date = "2026-12-20", occurrence = "2026-12-14"))
        CompleteQueue(db, server).add(PendingComplete("a", "2026-12-14"))
        reschedules.add(PendingReschedule("a", date = "2026-12-22", occurrence = "2026-12-21"))
        reschedules.add(PendingReschedule("a", date = "2026-12-23", occurrence = "2026-12-21"))

        assertEquals(
            listOf("due 2026-12-20", "complete null", "due 2026-12-23"),
            changes.load().map { "${it.kind} ${it.date}" },
        )
    }

    @Test
    fun aSentCompletion_KeepsTheDayItWasSent() {
        val changes = ChangeQueue(db, server)
        CompleteQueue(db, server).add(PendingComplete("a", "2026-12-14"))
        RescheduleQueue(db, server).add(PendingReschedule("a", date = "2026-12-30"))
        val (complete, due) = changes.load()

        changes.markSent(complete.key, java.time.LocalDate.parse("2026-12-15"))
        changes.markSent(due.key, java.time.LocalDate.parse("2026-12-15"))

        assertEquals(
            listOf("2026-12-15", "2026-12-30"),
            changes.load().map { it.date },
        )
    }

    @Test
    fun manySentChanges_AreRemovedTogether() {
        val changes = ChangeQueue(db, server)
        val queue = CompleteQueue(db, server)
        (1..1200).forEach { queue.add(PendingComplete("i$it", null)) }

        changes.remove(changes.load().map { it.key })

        assertTrue(changes.load().isEmpty())
    }

    @Test
    fun deliveries_KeepEachServerApart_AndDropTheOldestPastTheLimit() {
        val firing = book().firings.first()
        val mine = DeliveryQueue(db, server)
        val theirs = DeliveryQueue(db, other)
        theirs.add(listOf(DeliveryEntry.of(firing, DeliveryKind.Fired, now)))
        val many = (0..DeliveryQueue.MAX).map {
            DeliveryEntry.of(firing, DeliveryKind.Fired, now + it)
        }

        mine.add(many)

        assertEquals(DeliveryQueue.MAX, mine.load().size + theirs.load().size)
        assertEquals(many.last().id, mine.load().last().id)
        mine.remove(mine.load().map { it.id }.toSet())
        assertTrue(mine.load().isEmpty())
    }

    @Test
    fun legacyFiles_AreTakenIn_ThenDeleted() {
        val copy = copy()
        val book = book()
        val complete = PendingComplete("a", "2026-11-20", server = server)
        val reschedule = PendingReschedule("b", date = "2026-12-21", server = other)
        val delivery = DeliveryEntry.of(book.firings.first(), DeliveryKind.Shown, now)
            .copy(server = server)
        fun writeAll() {
            write("copy.json", NudgeJson.encodeToString(LocalCopy.serializer(), copy))
            write("firings.json", NudgeJson.encodeToString(FiringBook.serializer(), book))
            write("completes.json", fileOf("completes", PendingComplete.serializer(), complete))
            write("reschedules.json", fileOf("reschedules", PendingReschedule.serializer(), reschedule))
            write("deliveries.json", fileOf("deliveries", DeliveryEntry.serializer(), delivery))
            write("copy.json.new", "half written")
        }

        writeAll()
        LegacyFiles.takeIn(dir, db)
        // The same files again, as after a crash before the deletes:
        // nothing is added twice.
        writeAll()
        LegacyFiles.takeIn(dir, db)

        assertEquals(copy, CopyStore(db).load())
        assertEquals(book, FiringStore(db).load())
        assertEquals(listOf(complete), CompleteQueue(db, server).load())
        assertEquals(listOf(reschedule), RescheduleQueue(db, other).load())
        assertEquals(listOf(delivery), DeliveryQueue(db, server).load())
        assertTrue(dir.listFiles().orEmpty().isEmpty())
    }

    @Test
    fun legacyDeliveries_KeepTheFilesOrder_AcrossServers() {
        val firing = book().firings.first()
        // The oldest is the other server's; one more than the queue
        // keeps, so it is the one dropped.
        val entries = (0..DeliveryQueue.MAX).map {
            DeliveryEntry.of(firing, DeliveryKind.Fired, now + it)
                .copy(server = if (it % 2 == 0) other else server)
        }
        write(
            "deliveries.json",
            NudgeJson.encodeToString(
                kotlinx.serialization.builtins.ListSerializer(DeliveryEntry.serializer()),
                entries,
            ).let { """{"deliveries":$it}""" },
        )

        LegacyFiles.takeIn(dir, db)

        val kept = DeliveryQueue(db, other).load().map { it.id }
        assertFalse(entries.first().id in kept)
        assertEquals(entries.last().id, DeliveryQueue(db, other).load().last().id)
        assertEquals(DeliveryQueue.MAX / 2, DeliveryQueue(db, server).load().size)
    }

    @Test
    fun legacyFiles_ThatCannotBeRead_AreDeleted() {
        write("completes.json", "{ not json")

        LegacyFiles.takeIn(dir, db)

        assertTrue(CompleteQueue(db, server).load().isEmpty())
        assertFalse(File(dir, "completes.json").exists())
    }

    private fun write(name: String, text: String) = File(dir, name).writeText(text)

    /** An old queue file: one list under [field]. */
    private fun <T> fileOf(
        field: String,
        serializer: kotlinx.serialization.KSerializer<T>,
        value: T,
    ) = """{"$field":[${NudgeJson.encodeToString(serializer, value)}]}"""

    @Test
    fun undo_TakesTheNewMoveOff_AndPutsTheOneItReplacedBackInPlace() {
        val queue = ChangeQueue(db, server)
        val moves = RescheduleQueue(db, server)
        moves.add(PendingReschedule("a", date = "2026-11-21", key = "first"))
        queue.add(ChangeRow.DELETE, "b")
        val before = Before("a", queue.rowsOf("a"), emptyList())
        moves.add(PendingReschedule("a", date = "2026-11-23", key = "second"))
        val step = Undo.Step(
            before,
            queue.rowsOf("a").map { it.key }.toSet(),
            emptySet(),
            untilMs = 0,
        )
        assertEquals(setOf("second"), step.keys)

        queue.undo(step.keys, step.replaced)

        assertEquals(listOf("a", "b"), queue.load().map { it.itemId })
        assertEquals("2026-11-21", queue.load().first().date)
        assertEquals(listOf("first"), queue.rowsOf("a").map { it.key })
    }

    @Test
    fun isNext_WaitsForAnEarlierChangeThatCameBack() {
        val queue = ChangeQueue(db, server)
        val moves = RescheduleQueue(db, server)
        moves.add(PendingReschedule("a", date = "2026-11-21", key = "first"))
        val before = Before("a", queue.rowsOf("a"), emptyList())
        queue.add(ChangeRow.STOP_REPEAT, "a")
        moves.add(PendingReschedule("a", date = "2026-11-23", key = "second"))
        val batch = queue.load()
        assertTrue(queue.isNext(batch.first()))

        queue.undo(listOf("second"), before.rows)

        assertFalse(batch.any { queue.isNext(it) })
        queue.markSent("first", java.time.LocalDate.parse("2026-11-20"))
        assertTrue(queue.isNext(batch.first()))
    }

    @Test
    fun step_KnowsWhenTheItemChangedAgain() {
        val queue = ChangeQueue(db, server)
        val before = Before("a", queue.rowsOf("a"), emptyList())
        CompleteQueue(db, server).add(PendingComplete("a", null, key = "done"))
        val step = Undo.Step(before, setOf("done"), emptySet(), untilMs = 0)
        assertFalse(step.changedSince(queue.rowsOf("a").map { it.key }.toSet()))

        queue.add(ChangeRow.DELETE, "a")

        assertTrue(step.changedSince(queue.rowsOf("a").map { it.key }.toSet()))
    }

    @Test
    fun restoreItem_PutsItsReminderBackAsItShowed() {
        val book = book().let { made ->
            made.copy(firings = made.firings.map { it.copy(state = FiringState.Showing) })
        }
        val done = Firings.completeItem(book, "a")

        assertEquals(book, restoreItem(done, "a", book.firings))
    }

    @Test
    fun restoreItem_KeepsASnoozeMadeSince() {
        val before = book()
        val key = before.firings.first { it.itemId == "a" }.key
        val snoozed = before.copy(
            firings = before.firings.map {
                if (it.key == key) it.copy(alarmAtMs = it.alarmAtMs + 1) else it
            },
        )

        assertEquals(snoozed, restoreItem(snoozed, "a", before.firings, setOf(key)))
        assertEquals(before, restoreItem(snoozed, "a", before.firings))
    }
}
