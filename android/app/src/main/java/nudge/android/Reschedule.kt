package nudge.android

import java.time.DayOfWeek
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZonedDateTime
import java.time.format.DateTimeFormatter
import java.time.temporal.TemporalAdjusters
import java.util.Locale
import java.util.UUID
import kotlinx.serialization.Serializable

/**
 * A new due date made on the phone from a reminder, waiting to reach
 * the server: either a date (PUT /api/items/{id}/due, which keeps a
 * repeating item's rule, so only this occurrence moves) or, for a
 * repeating item, the next occurrence (POST /api/items/{id}/skip).
 * The key goes as the Idempotency-Key, so sending it twice moves the
 * item once.
 */
@Serializable
data class PendingReschedule(
    val itemId: String,
    /** ISO date, "2026-12-21"; null when skipping. */
    val date: String? = null,
    /** "07:00:00", or null for any time that day. */
    val time: String? = null,
    /** The occurrence being skipped, "2026-12-15"; set instead of
     * [date] to move on to the next occurrence. */
    val skip: String? = null,
    val key: String = UUID.randomUUID().toString(),
    /** The server address it was made for; another server never
     * gets it. */
    val server: String = "",
    /** With [date]: the occurrence of a repeating item it moves, so
     * that it is not shown again on a later one. */
    val occurrence: String? = null,
)

/**
 * The reschedules waiting to be sent, in the change queue, kept per
 * server as [CompleteQueue] keeps completions. A later reschedule of
 * the same item replaces one not sent yet.
 */
class RescheduleQueue(
    private val open: () -> NudgeDb,
    private val server: String,
) {
    /** On [db], already open. */
    constructor(db: NudgeDb, server: String) : this({ db }, server)

    // Opened at each use, inside io, so that a database that cannot
    // be opened fails as a failed read or write does.
    private val db: NudgeDb get() = open()

    /** This server's reschedules, oldest first, sent ones too. */
    fun load(): List<PendingReschedule> = io {
        db.queues().changes(server)
            .filter { it.kind == ChangeRow.DUE || it.kind == ChangeRow.SKIP }
            .map {
                PendingReschedule(
                    itemId = it.itemId,
                    date = it.date,
                    time = it.time,
                    skip = if (it.kind == ChangeRow.SKIP) it.occurrence else null,
                    key = it.key,
                    server = it.server,
                    occurrence = if (it.kind == ChangeRow.DUE) it.occurrence else null,
                )
            }
    }

    fun add(reschedule: PendingReschedule) = io {
        val skip = reschedule.skip
        db.queues().addMove(
            ChangeRow(
                key = reschedule.key,
                server = server,
                itemId = reschedule.itemId,
                kind = if (skip != null) ChangeRow.SKIP else ChangeRow.DUE,
                occurrence = skip ?: reschedule.occurrence,
                date = reschedule.date,
                time = reschedule.time,
            ),
        )
    }

    fun remove(key: String) = io { db.queues().removeChange(key) }

    fun itemIds(): Set<String> = load().map { it.itemId }.toSet()
}

/** Where the Reschedule sheet moves an item. */
sealed interface RescheduleTo {
    /** That day, at the item's due time. */
    data class Day(val date: LocalDate) : RescheduleTo

    /** The next time the repeat rule comes round. */
    data object NextOccurrence : RescheduleTo
}

/** One offer on the reminder's Snooze or Reschedule sheet. */
data class Choice<T>(val label: String, val value: T)

/** What the reminder's sheets offer, worked out from the clock. */
object ReminderChoices {
    private val dayFormat: DateTimeFormatter
        get() = DateTimeFormatter.ofPattern("EEE d MMM", Locale.UK)

    /** The instant a snooze "until [time]" ends: today at that
     * time, or tomorrow if it has passed. */
    fun snoozeUntil(time: LocalTime, now: ZonedDateTime): ZonedDateTime {
        val day = now.toLocalDate()
        for (date in listOf(day, day.plusDays(1))) {
            // In the hour the clocks go back, the time comes twice:
            // the first one still ahead counts.
            val early = date.atTime(time).atZone(now.zone)
                .withEarlierOffsetAtOverlap()
            val late = early.withLaterOffsetAtOverlap()
            listOf(early, late).firstOrNull { it.isAfter(now) }
                ?.let { return it }
        }
        return day.plusDays(2).atTime(time).atZone(now.zone)
    }

    /** Today, unless it is due today already; tomorrow; the same weekday a week after the item's due date
     * (a week from today if that has passed); next Monday. Without
     * a due date, a week from today. */
    fun reschedules(due: LocalDate?, today: LocalDate): List<Choice<LocalDate>> {
        val tomorrow = today.plusDays(1)
        val weekLater = (due ?: today).plusWeeks(1)
            .let { if (it.isAfter(today)) it else today.plusWeeks(1) }
        val monday = today.with(TemporalAdjusters.next(DayOfWeek.MONDAY))
        return listOfNotNull(
            Choice("Today (${today.format(dayFormat)})", today)
                .takeIf { due != today },
            Choice("Tomorrow (${tomorrow.format(dayFormat)})", tomorrow),
            Choice("A week later (${weekLater.format(dayFormat)})", weekLater),
            Choice("Next Monday (${monday.format(dayFormat)})", monday),
        ).distinctBy { it.value }
    }

    fun dayLabel(date: LocalDate): String = date.format(dayFormat)
}
