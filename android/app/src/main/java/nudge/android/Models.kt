package nudge.android

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

/*
 * What GET /api/sync answers, as the server's JSON spells it. Dates
 * are ISO text ("2026-11-20"), times "14:30:00", instants UTC with a
 * Z. Unknown properties are ignored, so a newer server can add some
 * without breaking an older app.
 */

val NudgeJson = Json {
    ignoreUnknownKeys = true
    explicitNulls = false
}

@Serializable
data class SyncView(
    val cursor: Long,
    /** Sent back as check, so a restored server answers in full. */
    val cursorCheck: Long? = null,
    val full: Boolean,
    val timeZone: String,
    val items: List<ItemView>,
    val reminderTimes: List<ReminderTime>,
    val projects: List<ProjectView>,
    val contexts: List<ContextView>,
    val itemsGone: List<String>,
    val projectsGone: List<String>,
    val contextsGone: List<String>,
    /** Where each repeating item sent moves when completed or
     * skipped; empty from an older server. */
    val next: List<NextView> = emptyList(),
)

/**
 * Where a repeating item moves if its current occurrence is
 * completed or skipped, as the server worked it out at the sync: the
 * phone moves it there itself when it is completed or skipped with
 * no signal, until the server's own answer comes.
 */
@Serializable
data class NextView(
    val itemId: String,
    /** The current occurrence this is after. */
    val occurrence: String,
    /** The next occurrence and new due date; the due time stays. */
    val date: String,
    val deferUntil: String? = null,
    val reminderTimes: List<NextReminderTime> = emptyList(),
)

@Serializable
data class NextReminderTime(
    val reminderId: String,
    val fireAt: String,
)

@Serializable
data class ItemView(
    val id: String,
    val title: String,
    val notes: String = "",
    /** inbox, nextAction, waitingFor or someday. */
    val list: String,
    /** none, low, medium or high. */
    val priority: String = "none",
    val projectId: String? = null,
    val contextIds: List<String> = emptyList(),
    val deferUntil: String? = null,
    val due: DueView? = null,
    val repeat: RepeatView? = null,
    val reminders: List<ReminderView> = emptyList(),
)

@Serializable
data class DueView(
    val date: String,
    val time: String? = null,
)

@Serializable
data class RepeatView(
    val rule: String,
    val mode: String,
    val start: String,
    val occurrence: String,
)

@Serializable
data class ReminderView(
    val id: String,
    val at: String? = null,
    val offsetMinutes: Int? = null,
)

/** When one reminder fires, as the server works it out. */
@Serializable
data class ReminderTime(
    val itemId: String,
    val reminderId: String,
    val fireAt: String,
)

@Serializable
data class ProjectView(
    val id: String,
    val name: String,
    val parentId: String? = null,
)

@Serializable
data class ContextView(
    val id: String,
    val name: String,
)
