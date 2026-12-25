package nudge.android

import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.time.ZonedDateTime
import java.time.temporal.ChronoUnit
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.jsonObject

/** The copy as the phone shows it, and what it could not place. */
data class Overlaid(
    val copy: LocalCopy,
    /** Items a change took out of the copy because the phone cannot
     * tell where they went: done for good, or a repeating item whose
     * next date it does not know. They come back, or not, with the
     * server's answer. */
    val hidden: Set<String>,
)

/**
 * The changes made on the phone, shown on top of the server's copy
 * at once, before the server has them. Each one is worked out as the
 * server would, as far as the copy allows: a new item is added, an
 * edited one takes its new fields, a deleted one goes;
 * completing an item that
 * does not repeat takes it out; completing or skipping a repeating
 * one moves it to the next date the server sent for that day
 * ([NextOccurrence]); a new due date replaces the old. Relative
 * reminders follow the due date. A new repeat rule takes the item to
 * its first day, as far as [Repeats.firstDay] can tell. Every change is safe to show again
 * on a copy that already has it: each one on a repeating item names
 * the occurrence it was for, and a copy that has moved past it is
 * left alone. A completion or skip the server took is placed by the
 * day it was sent, as the server placed it; one not sent yet by
 * [today].
 */
object Overlay {
    fun apply(
        copy: LocalCopy,
        changes: List<PendingChange>,
        today: LocalDate,
    ): Overlaid {
        var shown = copy
        val hidden = mutableSetOf<String>()
        for ((index, change) in changes.withIndex()) {
            if (change.kind == ChangeRow.CREATE) {
                shown = create(shown, change)
                continue
            }

            if (change.kind == ChangeRow.CHECKLIST) {
                shown = checklist(shown, change)
                continue
            }

            val item = shown.items.find { it.id == change.itemId } ?: continue
            shown = when (change.kind) {
                ChangeRow.COMPLETE -> complete(shown, item, change, today, hidden)
                ChangeRow.SKIP -> skip(shown, item, change, today, hidden)
                ChangeRow.DUE -> due(shown, item, change, changes.drop(index + 1))

                ChangeRow.EDIT -> replace(shown, edit(item, change.json))
                ChangeRow.CLEAR_DUE ->
                    if (item.repeat == null) replace(shown, item.copy(due = null)) else shown

                ChangeRow.ADD_CONTEXT -> change.json?.let { id ->
                    replace(shown, item.copy(contextIds = (item.contextIds + id).distinct()))
                } ?: shown

                ChangeRow.REMOVE_CONTEXT -> change.json?.let { id ->
                    replace(shown, item.copy(contextIds = item.contextIds - id))
                } ?: shown

                ChangeRow.REPEAT -> repeat(shown, item, change, changes.drop(index + 1))
                ChangeRow.STOP_REPEAT ->
                    replace(shown, item.copy(repeat = null), dropNext = true)

                ChangeRow.ADD_REMINDER -> addReminder(shown, item, change)
                ChangeRow.REMOVE_REMINDER -> replace(
                    shown,
                    item.copy(reminders = item.reminders.filter { it.id != change.json }),
                )

                ChangeRow.DELETE -> without(shown, item.id, hidden)

                else -> shown
            }
        }

        return Overlaid(shown, hidden)
    }

    /** [item] with the fields [json] has set, as PATCH sets them:
     * a field left out stays, a null project or deadline clears it. */
    fun edit(item: ItemView, json: String?): ItemView {
        val fields = json?.let {
            runCatching { NudgeJson.parseToJsonElement(it).jsonObject }.getOrNull()
        } ?: return item
        fun text(name: String): String? =
            (fields[name] as? JsonPrimitive)?.takeIf { it.isString }?.content
        var edited = item
        text("title")?.let { edited = edited.copy(title = it) }
        text("notes")?.let { edited = edited.copy(notes = it) }
        text("list")?.let { edited = edited.copy(list = it) }
        text("priority")?.let { edited = edited.copy(priority = it) }
        if ("projectId" in fields) {
            edited = edited.copy(projectId = text("projectId"))
        }
        if ("deadline" in fields) {
            edited = edited.copy(deadline = text("deadline"))
        }
        return edited
    }

    /** The project made a checklist, or an ordinary one again. */
    private fun checklist(copy: LocalCopy, change: PendingChange): LocalCopy {
        val set = change.json?.let {
            runCatching { NudgeJson.decodeFromString(ChecklistBody.serializer(), it) }.getOrNull()
        } ?: return copy
        return copy.copy(
            projects = copy.projects.map {
                if (it.id == change.itemId) it.copy(checklist = set.checklist) else it
            },
        )
    }

    /** The new item, unless the copy has it already (the server's
     * answer came) or its body cannot be read. */
    private fun create(copy: LocalCopy, change: PendingChange): LocalCopy {
        if (copy.items.any { it.id == change.itemId }) {
            return copy
        }

        val made = change.json?.let {
            runCatching { NudgeJson.decodeFromString(NewItem.serializer(), it) }.getOrNull()
        } ?: return copy
        val repeat = made.repeat?.let {
            RepeatView(rule = it.rule, mode = it.mode, start = it.start, occurrence = it.start)
        }
        val item = ItemView(
            id = change.itemId,
            title = made.title,
            list = made.list,
            priority = made.priority ?: "none",
            projectId = made.projectId,
            contextIds = made.contextIds ?: emptyList(),
            deadline = made.deadline,
            due = made.due ?: repeat?.let { DueView(it.start) },
            repeat = repeat,
        )
        return copy.copy(items = copy.items + item)
    }

    /** A new due date, unless the copy has moved past the
     * occurrence it was for. One made before the change named its
     * occurrence (taken in from an older version) is known to be
     * past when a completion or skip after it names an occurrence
     * the copy has left. */
    private fun due(
        copy: LocalCopy,
        item: ItemView,
        change: PendingChange,
        after: List<PendingChange>,
    ): LocalCopy {
        val date = change.date ?: return copy
        val repeat = item.repeat
        val passed = repeat != null && if (change.occurrence != null) {
            change.occurrence != repeat.occurrence
        } else {
            // One made before the item repeated: the copy has the
            // rule set after it, and so the date too.
            after.any { it.itemId == item.id && it.kind == ChangeRow.REPEAT } || after.any {
                it.itemId == item.id
                    && (it.kind == ChangeRow.COMPLETE || it.kind == ChangeRow.SKIP)
                    && it.occurrence != null
                    && it.occurrence != repeat.occurrence
            }
        }
        if (passed) {
            return copy
        }

        return replace(copy, item.copy(due = DueView(date, change.time)))
    }

    /** The item on a new repeat rule from its due date, unless the
     * copy has that rule already, or the server took this one and the
     * copy has a rule set after it. Its next dates were for the old
     * one. */
    private fun repeat(
        copy: LocalCopy,
        item: ItemView,
        change: PendingChange,
        after: List<PendingChange>,
    ): LocalCopy {
        val set = ruleOf(change) ?: return copy
        val due = item.due ?: return copy
        val has = item.repeat?.let { RepeatDraft(it.rule, it.mode) }
        val passed = change.sent && after.any {
            it.itemId == item.id && it.kind == ChangeRow.REPEAT && it.sent && ruleOf(it) == has
        }
        if (has == set || passed) {
            return copy
        }

        val first = Repeats.firstDay(set, LocalDate.parse(due.date))?.toString() ?: due.date
        return replace(
            copy,
            item.copy(
                due = due.copy(date = first),
                repeat = RepeatView(set.rule, set.mode, start = due.date, occurrence = first),
            ),
            dropNext = true,
        )
    }

    private fun ruleOf(change: PendingChange): RepeatDraft? = change.json?.let {
        runCatching { NudgeJson.decodeFromString(RepeatDraft.serializer(), it) }.getOrNull()
    }

    private fun addReminder(copy: LocalCopy, item: ItemView, change: PendingChange): LocalCopy {
        val reminder = change.json?.let {
            runCatching { NudgeJson.decodeFromString(ReminderView.serializer(), it) }.getOrNull()
        } ?: return copy
        val others = item.reminders.filter { it.id != reminder.id }
        return replace(copy, item.copy(reminders = others + reminder))
    }

    /** The day that places a completion or skip: the day it was
     * sent, once sent, or else [today]. */
    private fun dayOf(change: PendingChange, today: LocalDate): LocalDate =
        change.date?.takeIf { change.sent }
            ?.let { runCatching { LocalDate.parse(it) }.getOrNull() }
            ?: today

    private fun complete(
        copy: LocalCopy,
        item: ItemView,
        change: PendingChange,
        today: LocalDate,
        hidden: MutableSet<String>,
    ): LocalCopy {
        val repeat = item.repeat
            ?: return without(copy, item.id, hidden)
        if (change.occurrence != null && change.occurrence != repeat.occurrence) {
            return copy
        }

        val next = nextOf(copy, item.id, dayOf(change, today))
            ?: return without(copy, item.id, hidden)
        val day = next.next ?: return without(copy, item.id, hidden)
        return replace(copy, advance(item, day), dropNext = true)
    }

    private fun skip(
        copy: LocalCopy,
        item: ItemView,
        change: PendingChange,
        today: LocalDate,
        hidden: MutableSet<String>,
    ): LocalCopy {
        val repeat = item.repeat ?: return copy
        if (change.occurrence != null && change.occurrence != repeat.occurrence) {
            return copy
        }

        val next = nextOf(copy, item.id, dayOf(change, today))
            ?: return without(copy, item.id, hidden)
        // No later occurrence: the server refuses the skip.
        val day = next.next ?: return copy
        return replace(copy, advance(item, day), dropNext = true)
    }

    /** The run of days holding [today] for the item, if sent. */
    private fun nextOf(
        copy: LocalCopy,
        itemId: String,
        today: LocalDate,
    ): NextOccurrence? = copy.nextOccurrences.find {
        it.itemId == itemId
            && runCatching {
                !today.isBefore(LocalDate.parse(it.from))
                    && !today.isAfter(LocalDate.parse(it.through))
            }.getOrDefault(false)
    }

    /** The item moved on to [next], as the server's Complete does:
     * due date and occurrence both, keeping the time of day; a defer
     * date on or before the occurrence keeps its distance from it,
     * one after it is dropped. */
    fun advance(item: ItemView, next: String): ItemView {
        val repeat = item.repeat ?: return item
        val occurrence = LocalDate.parse(repeat.occurrence)
        val nextDay = LocalDate.parse(next)
        val defer = item.deferUntil?.let { LocalDate.parse(it) }
            ?.takeIf { !it.isAfter(occurrence) }
            ?.let { nextDay.plusDays(ChronoUnit.DAYS.between(occurrence, it)) }
        return item.copy(
            due = DueView(next, item.due?.time),
            repeat = repeat.copy(occurrence = next),
            deferUntil = defer?.toString(),
        )
    }

    private fun without(
        copy: LocalCopy,
        itemId: String,
        hidden: MutableSet<String>,
    ): LocalCopy {
        hidden += itemId
        return copy.copy(
            items = copy.items.filter { it.id != itemId },
            reminderTimes = copy.reminderTimes.filter { it.itemId != itemId },
            nextOccurrences = copy.nextOccurrences.filter { it.itemId != itemId },
        )
    }

    /** [item] in place of its old self, with its reminder times
     * worked out again. Its next dates are for the occurrence it had,
     * so after a move on they are dropped. */
    private fun replace(
        copy: LocalCopy,
        item: ItemView,
        dropNext: Boolean = false,
    ): LocalCopy {
        val zone = zoneOf(copy.timeZone)
        return copy.copy(
            items = copy.items.map { if (it.id == item.id) item else it },
            reminderTimes = copy.reminderTimes.filter { it.itemId != item.id }
                + reminderTimes(item, zone),
            nextOccurrences = if (dropNext) {
                copy.nextOccurrences.filter { it.itemId != item.id }
            } else {
                copy.nextOccurrences
            },
        )
    }

    /**
     * When each reminder of [item] fires, as the server works it
     * out: a fixed instant as it is; a relative one from the due date
     * and time (midnight with no time) on the wall clock, then put in
     * [zone], a time the clocks skip moving on by the gap and one
     * they repeat taking the first.
     */
    fun reminderTimes(item: ItemView, zone: ZoneId): List<ReminderTime> =
        item.reminders.sortedBy { it.id }.mapNotNull { reminder ->
            val at = reminder.at
            val offset = reminder.offsetMinutes
            val due = item.due
            val fireAt = when {
                at != null -> at
                offset == null || due == null -> null
                else -> {
                    val local = LocalDate.parse(due.date)
                        .atTime(due.time?.let { LocalTime.parse(it) } ?: LocalTime.MIDNIGHT)
                        .plusMinutes(offset.toLong())
                    ZonedDateTime.of(local, zone).toInstant().toString()
                }
            }
            fireAt?.let { ReminderTime(item.id, reminder.id, it) }
        }
}
