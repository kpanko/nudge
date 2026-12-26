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
    /** Absent from a server older than 2026-12-19. */
    val nextOccurrences: List<NextOccurrence> = emptyList(),
    val projects: List<ProjectView>,
    val contexts: List<ContextView>,
    val itemsGone: List<String>,
    val projectsGone: List<String>,
    val contextsGone: List<String>,
    /** The firings last answered with a snooze or a dismissal, on
     * any device or the web; null from a server that does not say. */
    val answers: List<ReminderAnswer>? = null,
)

/** The last answer to one firing, wherever it was given. */
@Serializable
data class ReminderAnswer(
    val id: String,
    val reminderId: String,
    val fireAt: String,
    /** snoozed or dismissed. */
    val kind: String,
    val at: String,
    /** For a snooze: when it comes back. */
    val until: String? = null,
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
    /** The day it must be done by, apart from the due date. */
    val deadline: String? = null,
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

/**
 * Where a repeating item goes when its current occurrence is
 * completed or skipped on a day from [from] through [through] (ISO
 * dates, the owner's zone): on to [next], or, if null, nowhere (the
 * series ends).
 */
@Serializable
data class NextOccurrence(
    val itemId: String,
    val from: String,
    val through: String,
    val next: String? = null,
)

@Serializable
data class ProjectView(
    val id: String,
    val name: String,
    val parentId: String? = null,
    /** A shopping list and the like: its items are neither next
     * actions nor counted. */
    val checklist: Boolean = false,
)

@Serializable
data class ContextView(
    val id: String,
    val name: String,
)
