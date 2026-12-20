package nudge.android

import java.time.Instant
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

/** Dates and times in words for the lists. */
object Words {
    private val dayFormat = DateTimeFormatter.ofPattern("EEE d MMM", Locale.UK)
    private val timeFormat = DateTimeFormatter.ofPattern("HH:mm", Locale.UK)

    fun due(due: DueView, today: LocalDate): String {
        val date = LocalDate.parse(due.date)
        val day = when (date) {
            today -> "Today"
            today.plusDays(1) -> "Tomorrow"
            today.minusDays(1) -> "Yesterday"
            else -> date.format(dayFormat)
        }
        val time = due.time?.let { LocalTime.parse(it).format(timeFormat) }
        return if (time == null) day else "$day $time"
    }

    fun day(date: LocalDate): String = date.format(dayFormat)

    fun instant(instant: Instant, zone: ZoneId): String {
        val local = instant.atZone(zone)
        return local.toLocalDate().format(dayFormat) + " " +
            local.toLocalTime().format(timeFormat)
    }
}
