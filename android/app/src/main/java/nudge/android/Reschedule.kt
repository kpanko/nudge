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
    /** When the server took it; null while waiting. */
    val sentAt: Long? = null,
    /** When it was queued; set by [RescheduleQueue.add]. */
    val queuedAt: Long = 0,
)

/**
 * The reschedules waiting to be sent, in the database, kept per
 * server as [CompleteQueue] keeps completions. A later move of the
 * same item to a day replaces those still waiting; skips of
 * different occurrences are all kept (see [QueueDao.addReschedule]).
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

    /** This server's reschedules waiting to be sent. */
    fun load(): List<PendingReschedule> = all().filter { it.sentAt == null }

    /** These and the ones sent since the last sync began. */
    fun all(): List<PendingReschedule> = io {
        db.queues().reschedules(server).map {
            PendingReschedule(
                itemId = it.itemId,
                date = it.date,
                time = it.time,
                skip = it.skip,
                key = it.key,
                server = it.server,
                sentAt = it.sentAt,
                queuedAt = it.queuedAt,
            )
        }
    }

    /** As [CompleteQueue.markSent]. */
    fun markSent(key: String, atMs: Long) = io {
        db.queues().markRescheduleSent(key, atMs)
    }

    /** As [CompleteQueue.forgetSentBefore]. */
    fun forgetSentBefore(startedMs: Long) = io {
        db.queues().forgetReschedulesSentBefore(server, startedMs)
    }

    fun add(reschedule: PendingReschedule) = io {
        db.queues().addReschedule(
            RescheduleRow(
                key = reschedule.key,
                itemId = reschedule.itemId,
                date = reschedule.date,
                time = reschedule.time,
                skip = reschedule.skip,
                server = server,
                queuedAt = System.currentTimeMillis(),
            ),
        )
    }

    fun remove(key: String) = io { db.queues().removeReschedule(key) }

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
        get() = DateTimeFormatter.ofPattern("EEE MMM d", Locale.getDefault())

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

    /** Tomorrow; the same weekday a week after the item's due date
     * (a week from today if that has passed); next Monday. Without
     * a due date, a week from today. */
    fun reschedules(due: LocalDate?, today: LocalDate): List<Choice<LocalDate>> {
        val tomorrow = today.plusDays(1)
        val weekLater = (due ?: today).plusWeeks(1)
            .let { if (it.isAfter(today)) it else today.plusWeeks(1) }
        val monday = today.with(TemporalAdjusters.next(DayOfWeek.MONDAY))
        return listOf(
            Choice("Tomorrow (${tomorrow.format(dayFormat)})", tomorrow),
            Choice("A week later (${weekLater.format(dayFormat)})", weekLater),
            Choice("Next Monday (${monday.format(dayFormat)})", monday),
        ).distinctBy { it.value }
    }

    fun dayLabel(date: LocalDate): String = date.format(dayFormat)
}
