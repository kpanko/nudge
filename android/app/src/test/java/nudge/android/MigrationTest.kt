package nudge.android

import android.content.ContextWrapper
import androidx.room.Room
import androidx.sqlite.driver.bundled.BundledSQLiteDriver
import androidx.sqlite.execSQL
import java.io.File
import java.nio.file.Files
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Test

/** A version 1 database, as the app before the change queue left
 * it, opened by this version. */
class MigrationTest {
    private val dir: File = Files.createTempDirectory("nudge").toFile()
    private val file = File(dir, "nudge.db")
    private val server = "https://nudge.example.com"

    @After
    fun close() {
        dir.deleteRecursively()
    }

    /** Version 1's tables, from schemas/.../1.json. */
    private fun writeVersion1() {
        val connection = BundledSQLiteDriver().open(file.path)
        val statements = listOf(
            "CREATE TABLE IF NOT EXISTS room_master_table " +
                "(id INTEGER PRIMARY KEY,identity_hash TEXT)",
            "INSERT OR REPLACE INTO room_master_table (id,identity_hash) " +
                "VALUES(42, 'c1c9d15075cd702c9bf7c6e2ec548663')",
            "CREATE TABLE `sync_state` (`id` INTEGER NOT NULL, `cursor` INTEGER NOT NULL, " +
                "`cursorCheck` INTEGER, `timeZone` TEXT NOT NULL, PRIMARY KEY(`id`))",
            "CREATE TABLE `copy_rows` (`kind` TEXT NOT NULL, `pos` INTEGER NOT NULL, " +
                "`json` TEXT NOT NULL, PRIMARY KEY(`kind`, `pos`))",
            "CREATE TABLE `firings` (`pos` INTEGER NOT NULL, `json` TEXT NOT NULL, " +
                "PRIMARY KEY(`pos`))",
            "CREATE TABLE `firing_state` (`id` INTEGER NOT NULL, " +
                "`nextCode` INTEGER NOT NULL, PRIMARY KEY(`id`))",
            "CREATE TABLE `pending_completes` (`seq` INTEGER PRIMARY KEY AUTOINCREMENT " +
                "NOT NULL, `key` TEXT NOT NULL, `itemId` TEXT NOT NULL, " +
                "`occurrence` TEXT, `server` TEXT NOT NULL)",
            "CREATE UNIQUE INDEX `index_pending_completes_key` ON `pending_completes` (`key`)",
            "CREATE TABLE `pending_reschedules` (`seq` INTEGER PRIMARY KEY AUTOINCREMENT " +
                "NOT NULL, `key` TEXT NOT NULL, `itemId` TEXT NOT NULL, `date` TEXT, " +
                "`time` TEXT, `skip` TEXT, `server` TEXT NOT NULL)",
            "CREATE UNIQUE INDEX `index_pending_reschedules_key` ON `pending_reschedules` (`key`)",
            "CREATE TABLE `pending_deliveries` (`seq` INTEGER PRIMARY KEY AUTOINCREMENT " +
                "NOT NULL, `id` TEXT NOT NULL, `itemId` TEXT NOT NULL, " +
                "`reminderId` TEXT NOT NULL, `fireAt` TEXT NOT NULL, `kind` TEXT NOT NULL, " +
                "`at` TEXT NOT NULL, `until` TEXT, `server` TEXT NOT NULL)",
            "CREATE UNIQUE INDEX `index_pending_deliveries_id` ON `pending_deliveries` (`id`)",
            "INSERT INTO pending_reschedules (key, itemId, date, time, skip, server) " +
                "VALUES ('k3', 'b', '2026-12-21', '07:00:00', NULL, '$server')",
            "INSERT INTO pending_reschedules (key, itemId, date, time, skip, server) " +
                "VALUES ('k4', 'c', NULL, NULL, '2026-12-15', '$server')",
            "INSERT INTO pending_completes (key, itemId, occurrence, server) " +
                "VALUES ('k1', 'a', NULL, '$server')",
            "INSERT INTO pending_completes (key, itemId, occurrence, server) " +
                "VALUES ('k2', 'w', '2026-12-14', '$server')",
            "PRAGMA user_version = 1",
        )
        statements.forEach { connection.execSQL(it) }
        connection.close()
    }

    @Test
    fun version1_QueuesMoveIntoTheChangeQueue_CompletionsFirst_ThroughVersion3() {
        writeVersion1()

        // Room asks the context where the file is.
        val context = object : ContextWrapper(null) {
            override fun getDatabasePath(name: String): File = File(name)
        }
        val db = Room.databaseBuilder(context, NudgeDb::class.java, file.path)
            .setDriver(BundledSQLiteDriver())
            .addMigrations(NudgeDb.ONE_CHANGE_QUEUE, NudgeDb.CHANGE_BODIES)
            .allowMainThreadQueries()
            .build()
        try {
            val changes = ChangeQueue(db, server).load()

            assertEquals(
                listOf(
                    "k1 complete a null null",
                    "k2 complete w 2026-12-14 null",
                    "k3 due b null 2026-12-21",
                    "k4 skip c 2026-12-15 null",
                ),
                changes.map { "${it.key} ${it.kind} ${it.itemId} ${it.occurrence} ${it.date}" },
            )
            assertEquals("07:00:00", changes[2].time)
            assertEquals(listOf(false), changes.map { it.sent }.distinct())
            assertEquals(listOf(null), changes.map { it.json }.distinct())
        } finally {
            db.close()
        }
    }
}
