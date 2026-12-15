package nudge.android

import android.content.Context
import android.database.sqlite.SQLiteException
import androidx.room.AutoMigration
import androidx.room.ColumnInfo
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

@Entity(
    tableName = "pending_completes",
    indices = [Index(value = ["key"], unique = true)],
)
data class CompleteRow(
    @PrimaryKey(autoGenerate = true) val seq: Long = 0,
    val key: String,
    val itemId: String,
    val occurrence: String?,
    val server: String,
    /** When the server took it; null while waiting. Kept until a
     * sync started after that, so the phone goes on showing the
     * item moved on (see [Pending]) until its copy says so. */
    @ColumnInfo(defaultValue = "NULL") val sentAt: Long? = null,
    /** When it was made, to send completions and reschedules in the
     * order they were made (0 before version 2): the clock, kept
     * rising across both queues by [QueueDao.nextQueuedAt]. */
    @ColumnInfo(defaultValue = "0") val queuedAt: Long = 0,
)

@Entity(
    tableName = "pending_reschedules",
    indices = [Index(value = ["key"], unique = true)],
)
data class RescheduleRow(
    @PrimaryKey(autoGenerate = true) val seq: Long = 0,
    val key: String,
    val itemId: String,
    val date: String?,
    val time: String?,
    val skip: String?,
    val server: String,
    /** As [CompleteRow.sentAt]. */
    @ColumnInfo(defaultValue = "NULL") val sentAt: Long? = null,
    /** As [CompleteRow.queuedAt]. */
    @ColumnInfo(defaultValue = "0") val queuedAt: Long = 0,
)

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

    @Insert(onConflict = OnConflictStrategy.REPLACE)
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
    @Query("SELECT * FROM pending_completes WHERE server = :server ORDER BY seq")
    abstract fun completes(server: String): List<CompleteRow>

    @Insert(onConflict = OnConflictStrategy.IGNORE)
    abstract fun putComplete(row: CompleteRow)

    @Query("DELETE FROM pending_completes WHERE key = :key")
    abstract fun removeComplete(key: String)

    @Query("UPDATE pending_completes SET sentAt = :at WHERE key = :key")
    abstract fun markCompleteSent(key: String, at: Long)

    @Query(
        "DELETE FROM pending_completes " +
            "WHERE server = :server AND sentAt < :before",
    )
    abstract fun forgetCompletesSentBefore(server: String, before: Long)

    @Query(
        "SELECT MAX(queuedAt) FROM (" +
            "SELECT queuedAt FROM pending_completes UNION ALL " +
            "SELECT queuedAt FROM pending_reschedules)",
    )
    abstract fun lastQueuedAt(): Long?

    /** [now], or just after the last row of either queue if the
     * clock says otherwise, so the order rows were made in holds even
     * if the clock goes back. */
    fun nextQueuedAt(now: Long): Long =
        maxOf(now, (lastQueuedAt() ?: 0) + 1)

    /** Adds [row] unless its server already has one for the same
     * occurrence of the item. */
    @Transaction
    open fun addComplete(row: CompleteRow) {
        val same = completes(row.server).any {
            it.itemId == row.itemId && it.occurrence == row.occurrence
        }
        if (!same) {
            putComplete(row.copy(queuedAt = nextQueuedAt(row.queuedAt)))
        }
    }

    @Query("SELECT * FROM pending_reschedules WHERE server = :server ORDER BY seq")
    abstract fun reschedules(server: String): List<RescheduleRow>

    @Insert(onConflict = OnConflictStrategy.IGNORE)
    abstract fun putReschedule(row: RescheduleRow)

    @Query(
        "DELETE FROM pending_reschedules " +
            "WHERE server = :server AND itemId = :itemId",
    )
    abstract fun removeReschedulesOf(server: String, itemId: String)

    @Query("DELETE FROM pending_reschedules WHERE key = :key")
    abstract fun removeReschedule(key: String)

    @Query("UPDATE pending_reschedules SET sentAt = :at WHERE key = :key")
    abstract fun markRescheduleSent(key: String, at: Long)

    @Query(
        "DELETE FROM pending_reschedules " +
            "WHERE server = :server AND sentAt < :before",
    )
    abstract fun forgetReschedulesSentBefore(server: String, before: Long)

    @Query(
        "DELETE FROM pending_reschedules " +
            "WHERE server = :server AND itemId = :itemId AND skip IS NULL",
    )
    abstract fun removeDayReschedulesOf(server: String, itemId: String)

    /** Puts a move to a day in place of any its server has for the
     * item. A skip replaces only a move to a day: skips of other
     * occurrences stay, in order, since each moves the item on from
     * where the one before left it, and one for the same occurrence
     * is kept instead of added again. */
    @Transaction
    open fun addReschedule(row: RescheduleRow) {
        if (row.skip == null) {
            removeReschedulesOf(row.server, row.itemId)
        } else if (
            reschedules(row.server).any {
                it.itemId == row.itemId && it.skip == row.skip
            }
        ) {
            return
        } else {
            removeDayReschedulesOf(row.server, row.itemId)
        }
        putReschedule(row.copy(queuedAt = nextQueuedAt(row.queuedAt)))
    }

    @Query("SELECT * FROM pending_deliveries WHERE server = :server ORDER BY seq")
    abstract fun deliveries(server: String): List<DeliveryRow>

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
        CompleteRow::class,
        RescheduleRow::class,
        DeliveryRow::class,
    ],
    version = 2,
    autoMigrations = [AutoMigration(from = 1, to = 2)],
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
                .allowMainThreadQueries()
                .build()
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
