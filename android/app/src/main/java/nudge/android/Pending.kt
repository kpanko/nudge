package nudge.android

/**
 * The copy as the phone shows it and sets alarms from: the last
 * sync's copy with the changes still waiting to be sent laid over it.
 *
 * A repeating item completed or skipped here moves on to the next
 * occurrence the last sync sent ([LocalCopy.next]), with its
 * reminders at their times for that occurrence, so its next alarm is
 * set even with no signal. It moves only that far: completed again
 * before a sync, it is left out like any other item being completed.
 * Items that cannot move on are listed in [completing] and
 * [rescheduling], as before.
 */
data class Pending(
    val copy: LocalCopy,
    /** Items completed here that did not move on: left out. */
    val completing: Set<String>,
    /** Items moved to another day here that did not move on. */
    val rescheduling: Set<String>,
) {
    companion object {
        fun of(
            copy: LocalCopy,
            completes: List<PendingComplete>,
            reschedules: List<PendingReschedule>,
        ): Pending {
            val next = copy.next.associateBy { it.itemId }
            val occurrenceOf = copy.items.associate {
                it.id to it.repeat?.occurrence
            }
            // A sent one for an occurrence the copy has already moved
            // past is in the copy: laid over it again, it would take
            // the next occurrence for done. One for the copy's own
            // occurrence or the one after it is not in the copy yet.
            // Dates are compared for equality only: an item completed
            // early can move to an earlier date.
            fun passed(itemId: String, occurrence: String?): Boolean {
                val now = occurrenceOf[itemId] ?: return false
                return occurrence != null &&
                    occurrence != now &&
                    occurrence != next[itemId]?.date
            }
            val completesOf = completes
                .filterNot { it.sentAt != null && passed(it.itemId, it.occurrence) }
                .groupBy { it.itemId }
            val reschedulesOf = reschedules
                .filterNot { it.sentAt != null && passed(it.itemId, it.skip) }
                .groupBy { it.itemId }
            val moved = mutableMapOf<String, NextView>()
            for (item in copy.items) {
                val step = next[item.id] ?: continue
                if (item.repeat?.occurrence != step.occurrence) {
                    continue
                }

                val itsCompletes = completesOf[item.id].orEmpty()
                val itsReschedules = reschedulesOf[item.id].orEmpty()
                val oneComplete = itsCompletes.singleOrNull()
                    ?.takeIf { it.occurrence in setOf(null, step.occurrence) }
                val oneSkip = itsReschedules.singleOrNull()
                    ?.takeIf { it.skip == step.occurrence }
                val movesOn = when {
                    oneComplete != null -> itsReschedules.isEmpty()
                    oneSkip != null -> itsCompletes.isEmpty()
                    else -> false
                }
                if (movesOn) {
                    moved[item.id] = step
                }
            }

            return Pending(
                copy = if (moved.isEmpty()) copy else copy.movedOn(moved),
                completing = completesOf.keys - moved.keys,
                rescheduling = reschedulesOf.keys - moved.keys,
            )
        }

        private fun LocalCopy.movedOn(moved: Map<String, NextView>) = copy(
            items = items.map { item ->
                val step = moved[item.id] ?: return@map item
                item.copy(
                    due = DueView(step.date, item.due?.time),
                    repeat = item.repeat?.copy(occurrence = step.date),
                    deferUntil = step.deferUntil,
                )
            },
            reminderTimes = reminderTimes.filter { it.itemId !in moved } +
                moved.values.flatMap { step ->
                    step.reminderTimes.map {
                        ReminderTime(step.itemId, it.reminderId, it.fireAt)
                    }
                },
            // What comes after the next occurrence is not known here.
            next = next.filter { it.itemId !in moved },
        )
    }
}
