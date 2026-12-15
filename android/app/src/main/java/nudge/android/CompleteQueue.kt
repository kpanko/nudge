package nudge.android

import java.util.UUID
import kotlinx.serialization.Serializable

/**
 * A completion made on the phone, waiting to reach the server. The
 * key goes as the Idempotency-Key, so sending it twice completes the
 * item once. [occurrence] is the occurrence of a repeating item the
 * notification was for, so that a late send cannot complete the next.
 */
@Serializable
data class PendingComplete(
    val itemId: String,
    val occurrence: String?,
    val key: String = UUID.randomUUID().toString(),
    /** The server address it was made for; another server never
     * gets it. */
    val server: String = "",
    /** When the server took it; null while waiting. */
    val sentAt: Long? = null,
    /** When it was queued; set by [CompleteQueue.add]. */
    val queuedAt: Long = 0,
)

/**
 * The completions waiting to be sent, in the database. A queue is for
 * one [server]: it adds for that server and reads only its entries,
 * and keeps those of any other server untouched.
 */
class CompleteQueue(
    private val open: () -> NudgeDb,
    private val server: String,
) {
    /** On [db], already open. */
    constructor(db: NudgeDb, server: String) : this({ db }, server)

    // Opened at each use, inside io, so that a database that cannot
    // be opened fails as a failed read or write does.
    private val db: NudgeDb get() = open()

    /** This server's completions waiting to be sent, oldest
     * first. */
    fun load(): List<PendingComplete> = all().filter { it.sentAt == null }

    /** These and the ones sent since the last sync began, which the
     * copy may not show yet. */
    fun all(): List<PendingComplete> = io {
        db.queues().completes(server).map {
            PendingComplete(
                itemId = it.itemId,
                occurrence = it.occurrence,
                key = it.key,
                server = it.server,
                sentAt = it.sentAt,
                queuedAt = it.queuedAt,
            )
        }
    }

    /** The server has it, at [atMs]; kept for [all] until a sync
     * that began after has been saved. */
    fun markSent(key: String, atMs: Long) = io {
        db.queues().markCompleteSent(key, atMs)
    }

    /** Those sent: kept until a sync that began after has been
     * saved (see [Syncer.whileNoSync]), then removed. */
    fun sentKeys(): List<String> =
        all().filter { it.sentAt != null }.map { it.key }

    /** Adds [complete] unless one for the same occurrence of its
     * item is waiting. A repeating item moved on with no signal (see
     * [Pending]) can be completed again for its next occurrence. */
    fun add(complete: PendingComplete) = io {
        db.queues().addComplete(
            CompleteRow(
                key = complete.key,
                itemId = complete.itemId,
                occurrence = complete.occurrence,
                server = server,
                queuedAt = System.currentTimeMillis(),
            ),
        )
    }

    fun remove(key: String) = io { db.queues().removeComplete(key) }

    fun itemIds(): Set<String> = load().map { it.itemId }.toSet()
}
