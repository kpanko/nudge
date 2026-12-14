package nudge.android

import java.io.File
import java.io.IOException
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
 * Keeps the [LocalCopy] in one file. A save is written to a new file
 * that then replaces the old one, so a crash mid-save leaves the old
 * copy whole.
 */
class CopyStore(private val file: File) {
    fun load(): LocalCopy? {
        if (!file.exists()) {
            return null
        }

        return try {
            NudgeJson.decodeFromString(LocalCopy.serializer(), file.readText())
        } catch (e: SerializationException) {
            // A copy this app cannot read is thrown away: the next
            // sync brings everything again.
            null
        } catch (e: IllegalArgumentException) {
            null
        }
    }

    fun save(copy: LocalCopy) {
        val temp = File(file.parentFile, file.name + ".new")
        temp.writeText(NudgeJson.encodeToString(LocalCopy.serializer(), copy))
        if (!temp.renameTo(file)) {
            temp.delete()
            throw IOException("Could not replace ${file.name}")
        }
    }

    fun clear() {
        file.delete()
    }
}
