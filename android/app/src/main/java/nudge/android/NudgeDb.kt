package nudge.android

import android.content.Context
import android.database.sqlite.SQLiteException
import androidx.room.Dao
import androidx.room.Database
import androidx.room.Entity
import androidx.room.Index
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.PrimaryKey
import androidx.room.Query
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.room.Transaction
import androidx.room.migration.Migration
import androidx.sqlite.SQLiteConnection
import androidx.sqlite.db.SupportSQLiteDatabase
import androidx.sqlite.execSQL
import java.io.IOException

/*
 * The phone's database: the synced copy, the firings and the queues
 * waiting for the server, which were JSON files before (see
 * [LegacyFiles]). Rows the phone only ever loads and saves whole (an
 * item, a firing) keep their JSON in one column, with [pos] for
 * their order; the queues have a column per field.
 */

@Entity(tableName = "sync_state")
data class SyncStateRow(
    @PrimaryKey val id: Int = 0,
    val cursor: Long,
    val cursorCheck: Long?,
    val timeZone: String,
)

/** One row of the copy: an item, a reminder time, a project or a
 * context, by [kind]. */
@Entity(tableName = "copy_rows", primaryKeys = ["kind", "pos"])
data class CopyRow(
    val kind: String,
    val pos: Int,
    val json: String,
)

@Entity(tableName = "firings")
data class FiringRow(
    @PrimaryKey val pos: Int,
    val json: String,
)

@Entity(tableName = "firing_state")
data class FiringStateRow(
    @PrimaryKey val id: Int = 0,
    val nextCode: Int,
)

/**
 * One change made on the phone, waiting for the server: all kinds
 * in one table, so they go in the order they were made. [kind] is
 * [ChangeRow.COMPLETE] (with the [occurrence] completed), [ChangeRow.DUE]
 * (a new [date] and [time], for the [occurrence] shown when made, if
 * it repeats), [ChangeRow.SKIP] (on from [occurrence]),
 * [ChangeRow.CREATE] (a new item, from [json]), and the editor's
 * kinds below. Once a completion or skip is sent, [date] is the day
 * it was sent, which chose where the server moved the item.
 */
@Entity(
    tableName = "pending_changes",
    indices = [Index(value = ["key"], unique = true)],
)
data class ChangeRow(
    @PrimaryKey(autoGenerate = true) val seq: Long = 0,
    val key: String,
    val server: String,
    val itemId: String,
    val kind: String,
    val occurrence: String? = null,
    val date: String? = null,
    val time: String? = null,
    /** The server took it; it stays, still shown on the copy, until
     * a sync that started after brings the server's own answer. */
    val sent: Boolean = false,
    /** The request's body, for a kind that has more than the
     * columns above hold ([CREATE]). */
    val json: String? = null,
) {
    companion object {
        const val COMPLETE = "complete"
        const val DUE = "due"
        const val SKIP = "skip"

        /** A new item, POST /api/items with [json], which names the
         * id the phone gave it ([itemId]). */
        const val CREATE = "create"

        /** PATCH /api/items/{id} with [json]: the fields it has. */
        const val EDIT = "edit"

        /** DELETE /api/items/{id}/due. */
        const val CLEAR_DUE = "clearDue"

        /** PUT /api/items/{id}/contexts/{[json]}. */
        const val ADD_CONTEXT = "addContext"

        /** DELETE /api/items/{id}/contexts/{[json]}. */
        const val REMOVE_CONTEXT = "removeContext"

        /** PUT /api/items/{id}/repeat with [json], a [RepeatDraft]:
         * the series starts from the due date. */
        const val REPEAT = "repeat"

        /** DELETE /api/items/{id}/repeat. */
        const val STOP_REPEAT = "stopRepeat"

        /** POST /api/items/{id}/reminders with [json], a
         * [ReminderView] with the id the phone gave it. */
        const val ADD_REMINDER = "addReminder"

        /** DELETE /api/items/{id}/reminders/{[json]}. */
        const val REMOVE_REMINDER = "removeReminder"

        /** DELETE /api/items/{id}. */
        const val DELETE = "delete"

        /** PATCH /api/projects/{id} with [json], a [ChecklistBody]:
         * [itemId] is the project's id here. */
        const val CHECKLIST = "checklist"
    }
}

@Entity(
    tableName = "pending_deliveries",
    indices = [Index(value = ["id"], unique = true)],
)
data class DeliveryRow(
    @PrimaryKey(autoGenerate = true) val seq: Long = 0,
    val id: String,
    val itemId: String,
    val reminderId: String,
    val fireAt: String,
    val kind: String,
    val at: String,
    val until: String?,
    val server: String,
)

@Dao
abstract class CopyDao {
    @Query("SELECT * FROM sync_state WHERE id = 0")
    abstract fun state(): SyncStateRow?

    @Query("SELECT * FROM copy_rows WHERE kind = :kind ORDER BY pos")
    abstract fun rows(kind: String): List<CopyRow>

    @Insert
    abstract fun putState(state: SyncStateRow)

    @Insert
    abstract fun putRows(rows: List<CopyRow>)

    @Query("DELETE FROM sync_state")
    abstract fun clearState()

    @Query("DELETE FROM copy_rows")
    abstract fun clearRows()

    @Transaction
    open fun replace(state: SyncStateRow, rows: List<CopyRow>) {
        clear()
        putState(state)
        putRows(rows)
    }

    @Transaction
    open fun clear() {
        clearState()
        clearRows()
    }
}

@Dao
abstract class FiringDao {
    @Query("SELECT * FROM firings ORDER BY pos")
    abstract fun rows(): List<FiringRow>

    @Query("SELECT * FROM firing_state WHERE id = 0")
    abstract fun state(): FiringStateRow?

    @Insert
    abstract fun putRows(rows: List<FiringRow>)

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    abstract fun putState(state: FiringStateRow)

    @Query("DELETE FROM firings")
    abstract fun clearRows()

    @Transaction
    open fun replace(rows: List<FiringRow>, state: FiringStateRow) {
        clearRows()
        putRows(rows)
        putState(state)
    }
}

@Dao
abstract class QueueDao {
    @Query("SELECT * FROM pending_changes WHERE server = :server ORDER BY seq")
    abstract fun changes(server: String): List<ChangeRow>

    // A key already there is a bug, so these fail rather than lose
    // the change; the caller then says it was not saved.
    @Insert
    abstract fun putChange(row: ChangeRow)

    @Insert
    abstract fun putChanges(rows: List<ChangeRow>)

    @Query("DELETE FROM pending_changes WHERE key = :key")
    abstract fun removeChange(key: String)

    @Query("DELETE FROM pending_changes WHERE key IN (:keys)")
    abstract fun removeChanges(keys: List<String>)

    /** Marks it sent; a completion or skip keeps [day], the day it
     * was sent, as its date. */
    @Query(
        "UPDATE pending_changes SET sent = 1, date = CASE " +
            "WHEN kind IN ('complete', 'skip') THEN :day ELSE date END " +
            "WHERE key = :key",
    )
    abstract fun markSent(key: String, day: String)

    /** The item's new due dates not sent yet, made since its last
     * completion or skip: one made before is for an earlier
     * occurrence, and the server must have it first. */
    @Query(
        "DELETE FROM pending_changes WHERE server = :server " +
            "AND itemId = :itemId AND kind = 'due' AND sent = 0 " +
            "AND seq > (SELECT COALESCE(MAX(seq), 0) FROM pending_changes " +
            "WHERE server = :server AND itemId = :itemId " +
            "AND kind IN ('complete', 'skip'))",
    )
    abstract fun removeUnsentDueOf(server: String, itemId: String)

    /** Adds [row], a completion, unless its server already has one
     * for the same occurrence of the item. */
    @Transaction
    open fun addComplete(row: ChangeRow) {
        val waiting = changes(row.server).any {
            it.kind == ChangeRow.COMPLETE
                && it.itemId == row.itemId
                && it.occurrence == row.occurrence
        }
        if (!waiting) {
            putChange(row)
        }
    }

    /** Adds [row], a move. A new due date takes the place of one
     * for the item not sent yet, unless a completion or skip came
     * between; a skip adds to them, as each skip moves on one more
     * occurrence. */
    @Transaction
    open fun addMove(row: ChangeRow) {
        if (row.kind == ChangeRow.DUE) {
            removeUnsentDueOf(row.server, row.itemId)
        }
        putChange(row)
    }

    @Query("SELECT * FROM pending_deliveries WHERE server = :server ORDER BY seq")
    abstract fun deliveries(server: String): List<DeliveryRow>

    /** One already there is left as it is: failing would drop the
     * whole batch, and the log is not worth stopping an alarm for. */
    @Insert(onConflict = OnConflictStrategy.IGNORE)
    abstract fun putDeliveries(rows: List<DeliveryRow>)

    @Query(
        "DELETE FROM pending_deliveries WHERE seq NOT IN " +
            "(SELECT seq FROM pending_deliveries ORDER BY seq DESC LIMIT :max)",
    )
    abstract fun keepNewest(max: Int)

    @Query("DELETE FROM pending_deliveries WHERE id IN (:ids)")
    abstract fun removeDeliveries(ids: List<String>)

    /** Adds [rows], then drops the oldest of every server's past
     * [max]. */
    @Transaction
    open fun addDeliveries(rows: List<DeliveryRow>, max: Int) {
        putDeliveries(rows)
        keepNewest(max)
    }
}

@Database(
    entities = [
        SyncStateRow::class,
        CopyRow::class,
        FiringRow::class,
        FiringStateRow::class,
        ChangeRow::class,
        DeliveryRow::class,
    ],
    version = 3,
)
abstract class NudgeDb : RoomDatabase() {
    abstract fun copy(): CopyDao

    abstract fun firings(): FiringDao

    abstract fun queues(): QueueDao

    companion object {
        @Volatile
        private var instance: NudgeDb? = null

        /**
         * The app's database, opened once. On first opening it takes
         * in the JSON files of an older version of the app; if that
         * fails, it throws IOException and is not kept open.
         *
         * Main-thread queries are allowed, as the files were read
         * there before; moving reads off it is a later step.
         */
        fun get(context: Context): NudgeDb = instance ?: synchronized(this) {
            instance ?: open(context.applicationContext).also {
                try {
                    LegacyFiles.takeIn(context.applicationContext.filesDir, it)
                } catch (e: IOException) {
                    // Tried again at the next use.
                    it.close()
                    throw e
                }
                instance = it
            }
        }

        private fun open(context: Context): NudgeDb =
            Room.databaseBuilder(context, NudgeDb::class.java, "nudge.db")
                .addMigrations(ONE_CHANGE_QUEUE, CHANGE_BODIES)
                .allowMainThreadQueries()
                .build()

        /**
         * Version 2 puts the completions and the reschedules in one
         * queue, pending_changes, completions first (the order they
         * were sent in before), each table oldest first.
         */
        val ONE_CHANGE_QUEUE: Migration = SqlMigration(
            1,
            2,
            listOf(
                "CREATE TABLE IF NOT EXISTS `pending_changes` (" +
                    "`seq` INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, " +
                    "`key` TEXT NOT NULL, `server` TEXT NOT NULL, " +
                    "`itemId` TEXT NOT NULL, `kind` TEXT NOT NULL, " +
                    "`occurrence` TEXT, `date` TEXT, `time` TEXT, " +
                    "`sent` INTEGER NOT NULL)",
                "CREATE UNIQUE INDEX IF NOT EXISTS " +
                    "`index_pending_changes_key` ON `pending_changes` (`key`)",
                "INSERT OR IGNORE INTO pending_changes " +
                    "(key, server, itemId, kind, occurrence, sent) " +
                    "SELECT key, server, itemId, 'complete', occurrence, 0 " +
                    "FROM pending_completes ORDER BY seq",
                "INSERT OR IGNORE INTO pending_changes " +
                    "(key, server, itemId, kind, occurrence, date, time, sent) " +
                    "SELECT key, server, itemId, " +
                    "CASE WHEN skip IS NULL THEN 'due' ELSE 'skip' END, " +
                    "skip, date, time, 0 " +
                    "FROM pending_reschedules ORDER BY seq",
                "DROP TABLE pending_completes",
                "DROP TABLE pending_reschedules",
            ),
        )

        /** Version 3 gives a change a body of its own, for new items
         * and edits. */
        val CHANGE_BODIES: Migration = SqlMigration(
            2,
            3,
            listOf("ALTER TABLE `pending_changes` ADD COLUMN `json` TEXT"),
        )
    }
}

/**
 * Runs a database step, turning a database failure into the
 * IOException that a failed file write gave before, which the
 * callers already handle.
 */
internal inline fun <T> io(block: () -> T): T = try {
    block()
} catch (e: SQLiteException) {
    throw IOException(e.message, e)
}

/** A migration that runs [statements] in order, on Android's SQLite
 * or on a driver's (the tests'). */
class SqlMigration(
    from: Int,
    to: Int,
    private val statements: List<String>,
) : Migration(from, to) {
    override fun migrate(db: SupportSQLiteDatabase) {
        statements.forEach { db.execSQL(it) }
    }

    override fun migrate(connection: SQLiteConnection) {
        statements.forEach { connection.execSQL(it) }
    }
}
