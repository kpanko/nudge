package nudge.android

import java.io.File
import java.io.IOException
import java.time.DayOfWeek
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZonedDateTime
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import java.time.temporal.TemporalAdjusters
import java.util.Locale
import java.util.UUID
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException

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
)

@Serializable
private data class RescheduleFile(
    val reschedules: List<PendingReschedule> = emptyList(),
)

/**
 * The reschedules waiting to be sent, in one file, kept per server as
 * [CompleteQueue] keeps completions. A later reschedule of the same
 * item replaces the one still waiting.
 */
class RescheduleQueue(private val file: File, private val server: String) {
    fun load(): List<PendingReschedule> =
        synchronized(lock) { all().filter { it.server == server } }

    fun add(reschedule: PendingReschedule) = synchronized(lock) {
        val others = all().filter {
            !(it.server == server && it.itemId == reschedule.itemId)
        }
        save(others + reschedule.copy(server = server))
    }

    fun remove(key: String) = synchronized(lock) {
        save(all().filter { it.key != key })
    }

    fun itemIds(): Set<String> = load().map { it.itemId }.toSet()

    private fun all(): List<PendingReschedule> {
        if (!file.exists()) {
            return emptyList()
        }

        return try {
            NudgeJson.decodeFromString(RescheduleFile.serializer(), file.readText())
                .reschedules
        } catch (e: SerializationException) {
            emptyList()
        } catch (e: IllegalArgumentException) {
            emptyList()
        }
    }

    private fun save(reschedules: List<PendingReschedule>) {
        val temp = File(file.parentFile, file.name + ".new")
        temp.writeText(
            NudgeJson.encodeToString(
                RescheduleFile.serializer(),
                RescheduleFile(reschedules),
            ),
        )
        if (!temp.renameTo(file)) {
            temp.delete()
            throw IOException("Could not replace ${file.name}")
        }
    }

    private companion object {
        val lock = Any()
    }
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
    private val timeFormat: DateTimeFormatter
        get() = DateTimeFormatter.ofLocalizedTime(FormatStyle.SHORT)
            .withLocale(Locale.getDefault())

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

    fun timeLabel(at: ZonedDateTime, now: ZonedDateTime): String {
        val time = at.format(timeFormat)
        return if (at.toLocalDate() == now.toLocalDate()) {
            time
        } else {
            "${at.format(dayFormat)} $time"
        }
    }
}
