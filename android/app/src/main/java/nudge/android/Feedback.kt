package nudge.android

import android.content.Context
import android.widget.Toast
import java.time.LocalDate
import java.time.ZonedDateTime

/** What the app says once something has been done, so that nothing
 * the owner does ends without a word. */
object Feedback {
    const val TOO_LATE = "Too late to undo: it was already sent, or changed again."

    /** Said when a reminder is swiped away. */
    const val SWIPED = "Swiped reminders come back in 10 minutes. " +
        "To end one, complete or reschedule it."

    /** Said on a reminder that came back after a swipe. */
    const val CAME_BACK = "Back because it was swiped away. " +
        "Complete, snooze or reschedule it to end it."

    /** Shows [text] in the lists' bar with an Undo of the latest
     * change of [itemId], or alone if that can't be undone. */
    fun offerUndo(context: Context, text: String, itemId: String) {
        val key = Undo.keyOf(itemId)
        if (key == null) {
            say(context, text)
        } else {
            Undo.offer.value = UndoOffer(text, key)
        }
    }

    /** Says [text] over whatever shows next: the screen it was done
     * on is mostly closing. */
    fun say(context: Context, text: String) {
        Toast.makeText(context.applicationContext, text, Toast.LENGTH_LONG).show()
    }

    /** An item ticked or completed; [next] is a repeating item's next
     * date, null if it has none or the phone does not know it. */
    fun completed(title: String, next: DueView?, today: LocalDate): String =
        "Completed: $title" + next?.let { ". Next: ${Words.movedTo(it, today)}" }.orEmpty()

    /** An item moved from the menu of a list's row. */
    fun moved(result: Rescheduled, today: LocalDate): String = when (result) {
        is Rescheduled.Moved -> "Rescheduled to " + (
            result.due?.let { Words.movedTo(it, today) } ?: "the next time it repeats"
            )
        Rescheduled.LastTime -> "It does not repeat again after this one. Pick a date instead."
        Rescheduled.Failed -> "Could not reschedule it. Open it again."
    }

    /** What Save in the editor did; [before] and [after] are the
     * item's due date as it was and as it is now. */
    fun saved(changed: Boolean, before: DueView?, after: DueView?, today: LocalDate): String =
        when {
            !changed -> "Nothing was changed."
            after == before -> "Saved."
            after == null -> "Saved. It has no due date now."
            else -> "Saved. Due ${Words.movedTo(after, today)}."
        }

    /** What the Snooze sheet turns into after a choice; [until] is
     * null if the reminder could not be snoozed, and [rings] whether
     * the phone lets Nudge set its alarm. */
    fun snoozed(until: ZonedDateTime?, today: LocalDate, rings: Boolean): RescheduleNotice {
        if (until == null) {
            return RescheduleNotice(
                heading = "Not snoozed",
                date = null,
                note = "The reminder is no longer showing, or that time has passed.",
                closes = false,
            )
        }

        val due = DueView(until.toLocalDate().toString(), until.toLocalTime().toString())
        return RescheduleNotice(
            heading = "Snoozed",
            date = "Until " + Words.movedTo(due, today),
            note = if (rings) {
                "Only this reminder moves. The item keeps its date."
            } else {
                "Android does not let Nudge set alarms now, so it may not come " +
                    "back on time. Open Nudge, then Health, to fix that."
            },
            closes = rings,
        )
    }
}
