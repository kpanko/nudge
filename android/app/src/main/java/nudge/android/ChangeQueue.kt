package nudge.android

import java.time.LocalDate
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
)

/**
 * The completions waiting to be sent, in the change queue. A queue is
 * for one [server]: it adds for that server and reads only its
 * entries, and keeps those of any other server untouched.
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

    /** This server's completions, oldest first, sent ones too. */
    fun load(): List<PendingComplete> = io {
        db.queues().changes(server)
            .filter { it.kind == ChangeRow.COMPLETE }
            .map { PendingComplete(it.itemId, it.occurrence, it.key, it.server) }
    }

    /** Adds [complete] unless one for its item is waiting. */
    fun add(complete: PendingComplete) = io {
        db.queues().addComplete(
            ChangeRow(
                key = complete.key,
                server = server,
                itemId = complete.itemId,
                kind = ChangeRow.COMPLETE,
                occurrence = complete.occurrence,
            ),
        )
    }

    fun remove(key: String) = io { db.queues().removeChange(key) }

    fun itemIds(): Set<String> = load().map { it.itemId }.toSet()
}

/** One change waiting in the queue, of any kind; see [ChangeRow]. */
data class PendingChange(
    val kind: String,
    val itemId: String,
    val occurrence: String? = null,
    val date: String? = null,
    val time: String? = null,
    val key: String = UUID.randomUUID().toString(),
    val sent: Boolean = false,
    val json: String? = null,
)

/**
 * Every change made on the phone for one [server], in the order made:
 * what the worker sends, and what the copy shows on top of the
 * server's answer until a sync brings the server's own.
 */
class ChangeQueue(
    private val open: () -> NudgeDb,
    private val server: String,
) {
    /** On [db], already open. */
    constructor(db: NudgeDb, server: String) : this({ db }, server)

    private val db: NudgeDb get() = open()

    fun load(): List<PendingChange> = io {
        db.queues().changes(server).map {
            PendingChange(
                kind = it.kind,
                itemId = it.itemId,
                occurrence = it.occurrence,
                date = it.date,
                time = it.time,
                key = it.key,
                sent = it.sent,
                json = it.json,
            )
        }
    }

    /** Adds a new item, [create], under the id it names. */
    fun addCreate(create: NewItem) = io {
        db.queues().putChange(
            ChangeRow(
                key = UUID.randomUUID().toString(),
                server = server,
                itemId = create.id,
                kind = ChangeRow.CREATE,
                json = NudgeJson.encodeToString(NewItem.serializer(), create),
            ),
        )
    }

    /** Adds [changes], in order, in one transaction. */
    fun addAll(changes: List<PendingChange>) = io {
        db.queues().putChanges(
            changes.map {
                ChangeRow(
                    key = it.key,
                    server = server,
                    itemId = it.itemId,
                    kind = it.kind,
                    occurrence = it.occurrence,
                    date = it.date,
                    time = it.time,
                    json = it.json,
                )
            },
        )
    }

    /** Adds a change of [kind] to [itemId], with [json] as its
     * body if the kind has one. */
    fun add(kind: String, itemId: String, json: String? = null) = io {
        db.queues().putChange(
            ChangeRow(
                key = UUID.randomUUID().toString(),
                server = server,
                itemId = itemId,
                kind = kind,
                json = json,
            ),
        )
    }

    /** The rows of [itemId], oldest first, sent ones too. */
    fun rowsOf(itemId: String): List<ChangeRow> = io {
        db.queues().changes(server).filter { it.itemId == itemId }
    }

    /** Whether [change] is the item's oldest one not yet sent. */
    fun isNext(change: PendingChange): Boolean =
        rowsOf(change.itemId).firstOrNull { !it.sent }?.key == change.key

    /** Undoes a change: its rows [added] go, and those it [replaced]
     * come back in their old places. */
    fun undo(added: Collection<String>, replaced: List<ChangeRow>) = io {
        db.runInTransaction {
            db.queues().removeChanges(added.toList())
            db.queues().putChanges(replaced)
        }
    }

    /** The server took it, on [day] in the owner's zone: kept, and
     * still shown, until the next sync has the server's answer. */
    fun markSent(key: String, day: LocalDate) = io {
        db.queues().markSent(key, day.toString())
    }

    /** Takes these off, once a sync after they were sent is saved. */
    fun remove(keys: Collection<String>) = io {
        // Under SQLite's oldest limit on bound values.
        keys.toList().chunked(500).forEach { db.queues().removeChanges(it) }
    }
}

/** Whether a project is a checklist, as PATCH /api/projects/{id}
 * takes it. */
@Serializable
data class ChecklistBody(val checklist: Boolean)

/**
 * A new item made on the phone, as POST /api/items takes it: the
 * phone picks the id, so later changes can name the item before the
 * server has it.
 */
@Serializable
data class NewItem(
    val id: String,
    val title: String,
    /** inbox, nextAction, waitingFor or someday. */
    val list: String = "inbox",
    val due: DueView? = null,
    /** high, medium, low or none; left out for none. */
    val priority: String? = null,
    val projectId: String? = null,
    val contextIds: List<String>? = null,
    /** An ISO day, apart from the due date. */
    val deadline: String? = null,
    val repeat: NewRepeat? = null,
)

/** A repeat for a new item, as POST /api/items takes it. */
@Serializable
data class NewRepeat(
    /** RRULE text. */
    val rule: String,
    /** fixedSchedule or afterCompletion. No default: the server
     * requires it, and a default would be left out of the JSON. */
    val mode: String,
    /** The first day, an ISO day. */
    val start: String,
)
