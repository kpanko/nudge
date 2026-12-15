package nudge.android

import java.time.Instant
import java.util.UUID
import kotlinx.serialization.Serializable

/** What happened to one firing on this phone, as the server's
 * delivery log names it. */
enum class DeliveryKind(val wire: String) {
    Scheduled("scheduled"),
    Fired("fired"),
    Shown("shown"),
    Blocked("blocked"),
    Completed("completed"),
    Snoozed("snoozed"),
    Swiped("swiped"),
    Rescheduled("rescheduled"),
}

/**
 * One entry of the delivery log, waiting to reach the server
 * (POST /api/deliveries). The id is made here, so an entry sent
 * twice is kept once.
 */
@Serializable
data class DeliveryEntry(
    val id: String,
    val itemId: String,
    val reminderId: String,
    val fireAt: String,
    val kind: String,
    val at: String,
    val until: String? = null,
    /** The server address it was made for; another server never
     * gets it. */
    val server: String = "",
) {
    companion object {
        fun of(
            firing: Firing,
            kind: DeliveryKind,
            atMs: Long,
            untilMs: Long? = null,
        ) = DeliveryEntry(
            id = UUID.randomUUID().toString(),
            itemId = firing.itemId,
            reminderId = firing.reminderId,
            fireAt = firing.fireAt
                ?: Instant.ofEpochMilli(firing.fireAtMs).toString(),
            kind = kind.wire,
            at = Instant.ofEpochMilli(atMs).toString(),
            until = untilMs?.let { Instant.ofEpochMilli(it).toString() },
        )
    }
}

/**
 * The delivery log entries waiting to be sent, in the database, kept
 * per server as [CompleteQueue] keeps completions. At most [MAX] are
 * kept; past that the oldest go, so a phone that never reaches the
 * server cannot fill its storage.
 */
class DeliveryQueue(
    private val open: () -> NudgeDb,
    private val server: String,
) {
    /** On [db], already open. */
    constructor(db: NudgeDb, server: String) : this({ db }, server)

    // Opened at each use, inside io, so that a database that cannot
    // be opened fails as a failed read or write does.
    private val db: NudgeDb get() = open()

    /** This server's entries, oldest first. */
    fun load(): List<DeliveryEntry> = io {
        db.queues().deliveries(server).map {
            DeliveryEntry(
                id = it.id,
                itemId = it.itemId,
                reminderId = it.reminderId,
                fireAt = it.fireAt,
                kind = it.kind,
                at = it.at,
                until = it.until,
                server = it.server,
            )
        }
    }

    fun add(entries: List<DeliveryEntry>) = io {
        if (entries.isNotEmpty()) {
            db.queues().addDeliveries(entries.map { row(it) }, MAX)
        }
    }

    fun remove(ids: Set<String>) = io {
        // SQLite takes at most 999 values in one statement.
        ids.chunked(BATCH).forEach { db.queues().removeDeliveries(it) }
    }

    private fun row(entry: DeliveryEntry) = row(entry, server)

    companion object {
        /** The most entries kept waiting. */
        const val MAX = 2000

        /** The most sent in one request, as the server allows. */
        const val BATCH = 500

        /** [entry] as a row, for [server]. */
        internal fun row(entry: DeliveryEntry, server: String) = DeliveryRow(
            id = entry.id,
            itemId = entry.itemId,
            reminderId = entry.reminderId,
            fireAt = entry.fireAt,
            kind = entry.kind,
            at = entry.at,
            until = entry.until,
            server = server,
        )
    }
}
