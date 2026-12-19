package nudge.android

import java.time.LocalDate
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
    /** The due date; the time of day stays as it was. */
    val due: LocalDate?,
) {
    companion object {
        fun of(item: ItemView) = ItemDraft(
            title = item.title,
            notes = item.notes,
            list = item.list,
            projectId = item.projectId,
            contextIds = item.contextIds,
            due = item.due?.date?.let { runCatching { LocalDate.parse(it) }.getOrNull() },
        )
    }
}

/** The changes that take an item to what the editor holds. */
object Edits {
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
            if (draft.projectId != before.projectId) {
                put("projectId", draft.projectId?.let { JsonPrimitive(it) } ?: JsonNull)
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

        val due = draft.due
        when {
            due == before.due -> Unit
            due != null -> changes += PendingChange(
                ChangeRow.DUE,
                item.id,
                occurrence = item.repeat?.occurrence,
                date = due.toString(),
                time = item.due?.time,
            )
            // A repeating item must keep a due date.
            item.repeat == null -> changes += PendingChange(ChangeRow.CLEAR_DUE, item.id)
        }

        return changes
    }
}
