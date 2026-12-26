package nudge.android

import java.time.LocalDate
import java.time.LocalTime
import java.time.format.DateTimeFormatter
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject

/** What the editor holds for an item. */
data class ItemDraft(
    val title: String,
    val notes: String,
    /** inbox, nextAction, waitingFor or someday. */
    val list: String,
    val projectId: String?,
    val contextIds: List<String>,
    val due: LocalDate?,
    /** Null if it does not repeat; one that does has a [due]. */
    val repeat: RepeatDraft? = null,
    val reminders: List<ReminderView> = emptyList(),
    /** Apart from [due]; null if none. */
    val deadline: LocalDate? = null,
    /** The time of day it is due; counts only with a [due] date. */
    val time: LocalTime? = null,
    /** none, low, medium or high. */
    val priority: String = "none",
) {
    /** Whether leaving the editor would lose something; the order
     * the contexts were ticked in does not count. */
    fun differsFrom(opened: ItemDraft): Boolean =
        copy(contextIds = emptyList()) != opened.copy(contextIds = emptyList())
            || contextIds.toSet() != opened.contextIds.toSet()

    companion object {
        fun of(item: ItemView) = ItemDraft(
            title = item.title,
            notes = item.notes,
            list = item.list,
            projectId = item.projectId,
            contextIds = item.contextIds,
            due = item.due?.date?.let { runCatching { LocalDate.parse(it) }.getOrNull() },
            repeat = item.repeat?.let { RepeatDraft(it.rule, it.mode) },
            reminders = item.reminders,
            deadline = item.deadline?.let { runCatching { LocalDate.parse(it) }.getOrNull() },
            time = item.due?.time?.let { runCatching { LocalTime.parse(it) }.getOrNull() },
            priority = item.priority,
        )
    }
}

/** The changes that take an item to what the editor holds. */
object Edits {
    /** As the server writes a time of day. */
    private val TIME = DateTimeFormatter.ofPattern("HH:mm:ss")

    /** The new repeat rules in [waiting] made after [refused], a new
     * date the server refused: each was to start from that date, and
     * sent alone would start from another. */
    fun restingOn(
        refused: PendingChange,
        waiting: List<PendingChange>,
    ): List<PendingChange> =
        if (refused.kind != ChangeRow.DUE) {
            emptyList()
        } else {
            waiting.dropWhile { it.key != refused.key }.filter {
                it.kind == ChangeRow.REPEAT && it.itemId == refused.itemId
            }
        }

    fun of(item: ItemView, draft: ItemDraft): List<PendingChange> {
        val changes = mutableListOf<PendingChange>()
        val before = ItemDraft.of(item)
        val fields = buildJsonObject {
            val title = draft.title.trim()
            if (title.isNotEmpty() && title != before.title) {
                put("title", JsonPrimitive(title))
            }
            if (draft.notes != before.notes) {
                put("notes", JsonPrimitive(draft.notes))
            }
            if (draft.list != before.list) {
                put("list", JsonPrimitive(draft.list))
            }
            if (draft.priority != before.priority) {
                put("priority", JsonPrimitive(draft.priority))
            }
            if (draft.projectId != before.projectId) {
                put("projectId", draft.projectId?.let { JsonPrimitive(it) } ?: JsonNull)
            }
            if (draft.deadline != before.deadline) {
                put("deadline", draft.deadline?.let { JsonPrimitive(it.toString()) } ?: JsonNull)
            }
        }
        if (fields.isNotEmpty()) {
            changes += PendingChange(ChangeRow.EDIT, item.id, json = fields.toString())
        }

        for (id in draft.contextIds - before.contextIds.toSet()) {
            changes += PendingChange(ChangeRow.ADD_CONTEXT, item.id, json = id)
        }
        for (id in before.contextIds - draft.contextIds.toSet()) {
            changes += PendingChange(ChangeRow.REMOVE_CONTEXT, item.id, json = id)
        }

        // A new date goes before a new rule, which starts from it,
        // and before Stop, as it names the occurrence it moves. Only
        // a date taken away goes after Stop: a repeating item must
        // have one.
        val due = draft.due
        val sameTime = draft.time == before.time
        val stop = draft.repeat == null && before.repeat != null
        if (stop && due == null) {
            changes += PendingChange(ChangeRow.STOP_REPEAT, item.id)
        }
        when {
            due == before.due && (due == null || sameTime) -> Unit
            due != null -> changes += PendingChange(
                ChangeRow.DUE,
                item.id,
                occurrence = item.repeat?.occurrence,
                date = due.toString(),
                time = if (sameTime) item.due?.time else draft.time?.format(TIME),
            )
            // A repeating item must keep a due date.
            draft.repeat == null -> changes += PendingChange(ChangeRow.CLEAR_DUE, item.id)
        }
        if (stop && due != null) {
            changes += PendingChange(ChangeRow.STOP_REPEAT, item.id)
        }
        if (draft.repeat != null && draft.repeat != before.repeat && due != null) {
            changes += PendingChange(
                ChangeRow.REPEAT,
                item.id,
                json = NudgeJson.encodeToString(RepeatDraft.serializer(), draft.repeat),
            )
        }

        val had = before.reminders.map { it.id }.toSet()
        val has = draft.reminders.map { it.id }.toSet()
        for (id in had - has) {
            changes += PendingChange(ChangeRow.REMOVE_REMINDER, item.id, json = id)
        }
        for (reminder in draft.reminders.filter { it.id !in had }) {
            changes += PendingChange(
                ChangeRow.ADD_REMINDER,
                item.id,
                json = NudgeJson.encodeToString(ReminderView.serializer(), reminder),
            )
        }

        return changes
    }
}
