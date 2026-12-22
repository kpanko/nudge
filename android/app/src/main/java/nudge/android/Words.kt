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
    private val dayYearFormat = DateTimeFormatter.ofPattern("EEE d MMM yyyy", Locale.UK)
    private val timeFormat = DateTimeFormatter.ofPattern("HH:mm", Locale.UK)

    fun due(due: DueView, today: LocalDate): String {
        val date = LocalDate.parse(due.date)
        val day = near(date, today) ?: date.format(dayFormat)
        val time = due.time?.let { LocalTime.parse(it).format(timeFormat) }
        return if (time == null) day else "$day $time"
    }

    /** "deadline Fri 27 Nov", as the web app's rows say it, with the
     * year when it is not this one: a deadline can be far off. */
    fun deadline(date: LocalDate, today: LocalDate): String =
        "deadline " + deadlineDay(date, today)

    /** The day alone, as [deadline] says it. */
    fun deadlineDay(date: LocalDate, today: LocalDate): String {
        val format = if (date.year == today.year) dayFormat else dayYearFormat
        return near(date, today) ?: date.format(format)
    }

    private fun near(date: LocalDate, today: LocalDate): String? = when (date) {
        today -> "Today"
        today.plusDays(1) -> "Tomorrow"
        today.minusDays(1) -> "Yesterday"
        else -> null
    }

    fun day(date: LocalDate): String = date.format(dayFormat)

    fun instant(instant: Instant, zone: ZoneId): String {
        val local = instant.atZone(zone)
        return local.toLocalDate().format(dayFormat) + " " +
            local.toLocalTime().format(timeFormat)
    }
}
