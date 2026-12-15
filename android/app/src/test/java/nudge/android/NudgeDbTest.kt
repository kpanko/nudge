package nudge.android

import android.content.ContextWrapper
import androidx.sqlite.execSQL
import androidx.room.Room
import androidx.sqlite.driver.bundled.BundledSQLiteDriver
import java.io.File
import java.nio.file.Files
import java.time.Instant
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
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
        val withNext = copy.copy(
            next = listOf(NextView("x", "2026-12-15", "2026-12-22")),
        )
        store.save(withNext)
        assertEquals(withNext, store.load())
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
    fun completes_KeepOnePerOccurrence_AndForgetBySentKey() {
        val queue = CompleteQueue(db, server)

        queue.add(PendingComplete("a", "2026-11-20"))
        queue.add(PendingComplete("a", "2026-11-20"))
        queue.add(PendingComplete("b", null))
        queue.add(PendingComplete("b", null))
        queue.add(PendingComplete("a", "2026-11-27"))

        assertEquals(setOf("a", "b"), queue.itemIds())
        assertEquals(listOf("a", "b", "a"), queue.load().map { it.itemId })
        queue.load().filter { it.itemId == "a" }.forEach { queue.remove(it.key) }
        assertEquals(setOf("b"), queue.itemIds())
    }

    @Test
    fun sent_StayInAll_UntilRemoved() {
        val completes = CompleteQueue(db, server)
        val reschedules = RescheduleQueue(db, server)
        val others = CompleteQueue(db, other)
        completes.add(PendingComplete("a", "2026-11-20"))
        reschedules.add(PendingReschedule("b", skip = "2026-12-15"))
        others.add(PendingComplete("a", "2026-11-20"))
        completes.markSent(completes.load().single().key, 1_000)
        reschedules.markSent(reschedules.load().single().key, 1_000)
        others.markSent(others.load().single().key, 1_000)

        assertTrue(completes.load().isEmpty())
        assertTrue(reschedules.load().isEmpty())
        assertEquals(1_000L, completes.all().single().sentAt)
        assertEquals("b", reschedules.all().single().itemId)

        assertEquals(completes.all().map { it.key }, completes.sentKeys())
        completes.sentKeys().forEach { completes.remove(it) }
        reschedules.sentKeys().forEach { reschedules.remove(it) }
        assertTrue(completes.all().isEmpty())
        assertTrue(reschedules.all().isEmpty())
        assertEquals(1, others.all().size)
    }

    @Test
    fun version1_File_MovesTo2_KeepingItsQueue() {
        val file = File(dir, "nudge.db")
        createVersion1(file)

        val context = object : ContextWrapper(null) {
            override fun getDatabasePath(name: String) = File(dir, name)
        }
        val moved = Room.databaseBuilder(
            context,
            NudgeDb::class.java,
            "nudge.db",
        )
            .setDriver(BundledSQLiteDriver())
            .allowMainThreadQueries()
            .build()
        try {
            val queue = CompleteQueue(moved, server)
            val kept = queue.load().single()
            assertEquals("a", kept.itemId)
            assertNull(kept.sentAt)
            queue.markSent(kept.key, 5)
            assertEquals(5L, queue.all().single().sentAt)
        } finally {
            moved.close()
        }
    }

    // Builds the tables as version 1 of the app left them, from the
    // schema Room exported then.
    private fun createVersion1(file: File) {
        val schema = Json.parseToJsonElement(
            File("schemas/nudge.android.NudgeDb/1.json").readText(),
        ).jsonObject.getValue("database").jsonObject
        val connection = BundledSQLiteDriver().open(file.path)
        try {
            schema.getValue("entities").jsonArray.forEach {
                val entity = it.jsonObject
                val table = entity.getValue("tableName").jsonPrimitive.content
                connection.execSQL(
                    entity.getValue("createSql").jsonPrimitive.content
                        .replace("\${TABLE_NAME}", table),
                )
                entity["indices"]?.jsonArray?.forEach { index ->
                    connection.execSQL(
                        index.jsonObject.getValue("createSql").jsonPrimitive
                            .content.replace("\${TABLE_NAME}", table),
                    )
                }
            }
            schema.getValue("setupQueries").jsonArray.forEach {
                connection.execSQL(it.jsonPrimitive.content)
            }
            connection.execSQL("PRAGMA user_version = 1")
            connection.execSQL(
                "INSERT INTO pending_completes " +
                    "(key, itemId, occurrence, server) " +
                    "VALUES ('k1', 'a', '2026-11-20', '$server')",
            )
        } finally {
            connection.close()
        }
    }

    @Test
    fun skips_OfOtherOccurrences_StayInOrder_ADayReplacesThem() {
        val queue = RescheduleQueue(db, server)

        queue.add(PendingReschedule("a", skip = "2026-12-15"))
        queue.add(PendingReschedule("a", skip = "2026-12-15"))
        queue.add(PendingReschedule("a", skip = "2026-12-22"))
        assertEquals(
            listOf("2026-12-15", "2026-12-22"),
            queue.load().map { it.skip },
        )

        queue.add(PendingReschedule("a", date = "2026-12-30"))
        queue.add(PendingReschedule("a", skip = "2026-12-29"))
        assertEquals(listOf("2026-12-29"), queue.load().map { it.skip })
    }

    @Test
    fun worker_SendsBothQueues_InTheOrderTheyWereMade() {
        val completes = CompleteQueue(db, server)
        val reschedules = RescheduleQueue(db, server)
        reschedules.add(PendingReschedule("a", skip = "2026-12-15"))
        Thread.sleep(2)
        completes.add(PendingComplete("a", "2026-12-22"))

        // Even with the clock gone back in between.
        db.queues().addComplete(
            CompleteRow(
                key = "k2",
                itemId = "b",
                occurrence = null,
                server = server,
                queuedAt = 1,
            ),
        )

        val order = CompleteWorker.inOrder(completes.load(), reschedules.load())

        assertTrue(order[0] is PendingReschedule)
        assertEquals("b", (order[2] as PendingComplete).itemId)
        assertTrue(order[1] is PendingComplete)
        assertTrue(completes.load().all { it.queuedAt > 1 })
    }

    @Test
    fun copyAndSentRemoval_StopTogether() {
        val store = CopyStore(db)
        val completes = CompleteQueue(db, server)
        completes.add(PendingComplete("a", "2026-11-20"))
        val key = completes.load().single().key
        completes.markSent(key, 5)

        // As a sync saves, stopped halfway.
        runCatching {
            db.runInTransaction {
                store.save(copy())
                completes.remove(key)
                error("stopped")
            }
        }

        assertNull(store.load())
        assertEquals(listOf(key), completes.sentKeys())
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
    fun reschedules_KeepTheLatestPerItem_AndEachServerApart() {
        val queue = RescheduleQueue(db, server)
        val second = RescheduleQueue(db, other)

        queue.add(PendingReschedule("a", date = "2026-12-21"))
        queue.add(PendingReschedule("a", skip = "2026-12-15"))
        queue.add(PendingReschedule("b", date = "2026-12-16", time = "07:00:00"))
        second.add(PendingReschedule("a", date = "2026-12-30"))

        assertEquals(setOf("a", "b"), queue.itemIds())
        assertEquals("2026-12-15", queue.load().single { it.itemId == "a" }.skip)
        assertEquals("07:00:00", queue.load().single { it.itemId == "b" }.time)
        queue.remove(queue.load().single { it.itemId == "a" }.key)
        assertEquals(setOf("b"), queue.itemIds())
        assertEquals(setOf("a"), second.itemIds())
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
        // Each is stamped with when it was taken in.
        assertEquals(
            listOf(complete),
            CompleteQueue(db, server).load().map { it.copy(queuedAt = 0) },
        )
        assertEquals(
            listOf(reschedule),
            RescheduleQueue(db, other).load().map { it.copy(queuedAt = 0) },
        )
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
}
