package nudge.android

import kotlinx.serialization.KSerializer
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException

/**
 * The phone's copy of the owner's open items, projects and
 * contexts, as the last sync left it. [cursor] is what the next
 * sync sends as after.
 */
@Serializable
data class LocalCopy(
    val cursor: Long,
    /** Goes with [cursor] as check; null from an older server. */
    val cursorCheck: Long? = null,
    val timeZone: String,
    val items: List<ItemView>,
    val reminderTimes: List<ReminderTime>,
    val projects: List<ProjectView>,
    val contexts: List<ContextView>,
    /** Where each repeating item goes when completed or skipped; see
     * [NextOccurrence]. */
    val nextOccurrences: List<NextOccurrence> = emptyList(),
) {
    /**
     * This copy brought up to date with [answer]: replaced by a full
     * answer, otherwise with every row the answer sends put in place
     * of the old one and every row it lists as gone taken out.
     */
    fun apply(answer: SyncView): LocalCopy {
        if (answer.full) {
            return of(answer)
        }

        val sentItems = answer.items.map { it.id }.toSet()
        val itemsOut = sentItems + answer.itemsGone
        return LocalCopy(
            cursor = answer.cursor,
            cursorCheck = answer.cursorCheck,
            timeZone = answer.timeZone,
            items = replace(items, answer.items, itemsOut) { it.id },
            reminderTimes = reminderTimes.filter { it.itemId !in itemsOut }
                + answer.reminderTimes,
            nextOccurrences = nextOccurrences.filter { it.itemId !in itemsOut }
                + answer.nextOccurrences,
            projects = replace(
                projects,
                answer.projects,
                answer.projects.map { it.id }.toSet() + answer.projectsGone,
            ) { it.id },
            contexts = replace(
                contexts,
                answer.contexts,
                answer.contexts.map { it.id }.toSet() + answer.contextsGone,
            ) { it.id },
        )
    }

    companion object {
        fun of(answer: SyncView): LocalCopy = LocalCopy(
            cursor = answer.cursor,
            cursorCheck = answer.cursorCheck,
            timeZone = answer.timeZone,
            items = answer.items,
            reminderTimes = answer.reminderTimes,
            projects = answer.projects,
            contexts = answer.contexts,
            nextOccurrences = answer.nextOccurrences,
        )

        private fun <T> replace(
            old: List<T>,
            sent: List<T>,
            out: Set<String>,
            id: (T) -> String,
        ): List<T> = old.filter { id(it) !in out } + sent
    }
}

/**
 * Keeps the [LocalCopy] in the database, replaced whole in one
 * transaction, so a crash mid-save leaves the old copy whole.
 */
class CopyStore(private val open: () -> NudgeDb) {
    /** On [db], already open. */
    constructor(db: NudgeDb) : this({ db })

    // Opened at each use, inside io, so that a database that cannot
    // be opened fails as a failed read or write does.
    private val db: NudgeDb get() = open()

    fun load(): LocalCopy? = io {
        val opened = db
        // One read transaction, so a save in between cannot mix two
        // copies.
        opened.runInTransaction<LocalCopy?> { read(opened.copy()) }
    }

    private fun read(dao: CopyDao): LocalCopy? {
        val state = dao.state() ?: return null
        return try {
            LocalCopy(
                cursor = state.cursor,
                cursorCheck = state.cursorCheck,
                timeZone = state.timeZone,
                items = dao.decode(ITEM, ItemView.serializer()),
                reminderTimes = dao.decode(TIME, ReminderTime.serializer()),
                projects = dao.decode(PROJECT, ProjectView.serializer()),
                contexts = dao.decode(CONTEXT, ContextView.serializer()),
                nextOccurrences = dao.decode(NEXT, NextOccurrence.serializer()),
            )
        } catch (e: SerializationException) {
            // A copy this app cannot read is thrown away: the next
            // sync brings everything again.
            null
        } catch (e: IllegalArgumentException) {
            null
        }
    }

    fun save(copy: LocalCopy) = io {
        val rows = rows(ITEM, copy.items, ItemView.serializer()) +
            rows(TIME, copy.reminderTimes, ReminderTime.serializer()) +
            rows(PROJECT, copy.projects, ProjectView.serializer()) +
            rows(CONTEXT, copy.contexts, ContextView.serializer()) +
            rows(NEXT, copy.nextOccurrences, NextOccurrence.serializer())
        db.copy().replace(
            SyncStateRow(
                cursor = copy.cursor,
                cursorCheck = copy.cursorCheck,
                timeZone = copy.timeZone,
            ),
            rows,
        )
    }

    fun clear() = io { db.copy().clear() }

    private fun <T> CopyDao.decode(
        kind: String,
        serializer: KSerializer<T>,
    ): List<T> = rows(kind).map { NudgeJson.decodeFromString(serializer, it.json) }

    private fun <T> rows(
        kind: String,
        values: List<T>,
        serializer: KSerializer<T>,
    ): List<CopyRow> = values.mapIndexed { pos, value ->
        CopyRow(kind, pos, NudgeJson.encodeToString(serializer, value))
    }

    private companion object {
        const val ITEM = "item"
        const val TIME = "time"
        const val PROJECT = "project"
        const val CONTEXT = "context"
        const val NEXT = "next"
    }
}
