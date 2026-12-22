package nudge.android

import java.time.LocalDate
import java.time.LocalTime
import java.time.temporal.ChronoUnit
import java.util.Locale
import kotlinx.serialization.Serializable

/** How the editor has an item repeat: what PUT
 * /api/items/{id}/repeat takes, the due date being the start. */
@Serializable
data class RepeatDraft(
    /** RRULE text, spelled as the server spells it. */
    val rule: String,
    /** fixedSchedule or afterCompletion. */
    val mode: String,
)

/** The parts of a "Every ... " rule the Custom dialog makes. */
data class CustomRepeat(
    val every: Int,
    /** DAILY, WEEKLY, MONTHLY or YEARLY. */
    val unit: String,
    /** For WEEKLY: day codes, "MO". */
    val days: Set<String> = emptySet(),
)

/**
 * Repeat rules on the phone: the choices the editor offers, a rule in
 * words (as the web app's Plain.cs says it), and the first day of the
 * simple rules the editor makes. Where an item goes once completed
 * comes from the server ([NextOccurrence]), not from here.
 */
object Repeats {
    const val FIXED = "fixedSchedule"
    const val AFTER = "afterCompletion"

    /** The longest interval in years the server takes. Those it
     * takes in the other units are longer than the editor's three
     * digits. */
    const val MAX_YEARS = 400

    /** Monday first, as the server counts weeks. */
    val DAYS = listOf(
        "MO" to "Monday",
        "TU" to "Tuesday",
        "WE" to "Wednesday",
        "TH" to "Thursday",
        "FR" to "Friday",
        "SA" to "Saturday",
        "SU" to "Sunday",
    )

    private val WORK_WEEK = setOf("MO", "TU", "WE", "TH", "FR")
    private val MONTHS = listOf(
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December",
    )

    fun codeOf(day: LocalDate): String = DAYS[day.dayOfWeek.value - 1].first

    /** The common rules, the weekly ones on [day]'s weekday: the web
     * app's list. */
    fun presets(day: LocalDate): List<String> {
        val code = codeOf(day)
        return listOf(
            "FREQ=DAILY",
            "FREQ=DAILY;BYDAY=MO,TU,WE,TH,FR",
            "FREQ=WEEKLY;BYDAY=$code",
            "FREQ=WEEKLY;INTERVAL=2;BYDAY=$code",
            "FREQ=MONTHLY",
            "FREQ=MONTHLY;INTERVAL=3",
            "FREQ=MONTHLY;INTERVAL=6",
            "FREQ=YEARLY",
        )
    }

    fun ruleOf(custom: CustomRepeat): String {
        val interval = if (custom.every == 1) "" else ";INTERVAL=${custom.every}"
        val days = DAYS.map { it.first }.filter { it in custom.days }
        val byDay = if (custom.unit == "WEEKLY" && days.isNotEmpty()) {
            ";BYDAY=" + days.joinToString(",")
        } else {
            ""
        }
        return "FREQ=${custom.unit}$interval$byDay"
    }

    /** [rule] as the Custom dialog would hold it, or null if the
     * dialog could not have made it. */
    fun customOf(rule: String): CustomRepeat? {
        val parts = partsOf(rule) ?: return null
        val days = parts.list("BYDAY").toSet()
        val custom = CustomRepeat(parts.interval, parts.unit, days)
        return custom.takeIf { ruleOf(it) == rule }
    }

    /**
     * The first day a series from [start] falls on, as the server
     * places it: [start] itself after completion, else the first day
     * from there the rule allows. Null for a fixed rule with parts
     * the editor does not make.
     */
    fun firstDay(repeat: RepeatDraft, start: LocalDate): LocalDate? {
        if (repeat.mode == AFTER) {
            return start
        }

        val parts = partsOf(repeat.rule) ?: return null
        if (!parts.only("FREQ", "INTERVAL", "BYDAY")) {
            return null
        }

        val days = parts.list("BYDAY")
        if (days.isEmpty()) {
            return start
        }

        val codes = DAYS.map { it.first }
        val daily = parts.unit == "DAILY"
        if ((!daily && parts.unit != "WEEKLY") || days.any { it !in codes }) {
            return null
        }

        val monday = start.minusDays(start.dayOfWeek.value - 1L)
        val last = 7L * parts.interval + 7
        return (0..last).asSequence()
            .map { start.plusDays(it) }
            .firstOrNull {
                val passed = if (daily) {
                    ChronoUnit.DAYS.between(start, it)
                } else {
                    ChronoUnit.DAYS.between(monday, it) / 7
                }
                passed % parts.interval == 0L && codeOf(it) in days
            }
    }

    /** The rule and its end in words, or the rule as it is when
     * these words would misdescribe it. */
    fun words(rule: String): String {
        val parts = partsOf(rule) ?: return rule
        val said = ruleWords(parts) ?: return rule
        val until = parts["UNTIL"] ?: return said
        val last = runCatching {
            LocalDate.of(
                until.substring(0, 4).toInt(),
                until.substring(4, 6).toInt(),
                until.substring(6, 8).toInt(),
            )
        }.getOrNull() ?: return rule
        val month = MONTHS[last.monthValue - 1].take(3)
        return "$said through ${last.dayOfMonth} $month ${last.year}"
    }

    private fun ruleWords(parts: Parts): String? {
        val every = "Every " +
            (if (parts.interval == 1) "" else "${parts.interval} ") +
            UNITS.getValue(parts.unit) +
            (if (parts.interval == 1) "" else "s")
        val byDay = parts.list("BYDAY")
        val byMonthDay = parts.list("BYMONTHDAY")
        val byMonth = parts.list("BYMONTH")
        return when {
            !parts.only("FREQ", "INTERVAL", "BYDAY", "BYMONTHDAY", "BYMONTH", "UNTIL") -> null
            byDay.isEmpty() && byMonthDay.isEmpty() && byMonth.isEmpty() -> every
            parts.unit == "DAILY" -> "Every weekday".takeIf {
                parts.interval == 1 && byDay.toSet() == WORK_WEEK
                    && byMonthDay.isEmpty() && byMonth.isEmpty()
            }

            parts.unit == "WEEKLY" -> {
                val names = DAYS.filter { it.first in byDay }.map { it.second }
                "$every on ${listed(names)}".takeIf {
                    byMonthDay.isEmpty() && byMonth.isEmpty()
                        && names.size == byDay.toSet().size
                }
            }

            parts.unit == "MONTHLY" && byMonth.isEmpty() -> when {
                byMonthDay.size == 1 && byDay.isEmpty() -> monthDay(byMonthDay[0])
                byMonthDay.isEmpty() && byDay.size == 1 -> nthWeekday(byDay[0])
                else -> null
            }?.let { "$every on $it" }

            parts.unit == "YEARLY"
                && byMonth.size == 1 && byMonthDay.size == 1 && byDay.isEmpty() -> {
                val month = byMonth[0].toIntOrNull()?.takeIf { it in 1..12 }
                val day = byMonthDay[0].toIntOrNull()
                // A day that some years lack is moved, which these
                // words would not say. 2025 is not a leap year.
                if (month == null || day == null
                    || day !in 1..LocalDate.of(2025, month, 1).lengthOfMonth()
                ) {
                    null
                } else {
                    "$every on $day ${MONTHS[month - 1]}"
                }
            }

            else -> null
        }
    }

    private fun monthDay(text: String): String? {
        val day = text.toIntOrNull() ?: return null
        return when {
            day == -1 -> "the last day"
            day < 1 -> null
            // The rule moves a day a month lacks back to its last.
            day > 28 -> "the ${ordinal(day)} (or the last day of a shorter month)"
            else -> "the ${ordinal(day)}"
        }
    }

    private fun nthWeekday(text: String): String? {
        val name = DAYS.find { it.first == text.takeLast(2) }?.second ?: return null
        val nth = when (text.dropLast(2)) {
            "1" -> "first"
            "2" -> "second"
            "3" -> "third"
            "4" -> "fourth"
            "-1" -> "last"
            else -> return null
        }
        return "the $nth $name"
    }

    private fun ordinal(number: Int): String = number.toString() + when {
        number % 100 in 11..13 -> "th"
        number % 10 == 1 -> "st"
        number % 10 == 2 -> "nd"
        number % 10 == 3 -> "rd"
        else -> "th"
    }

    private fun listed(names: List<String>): String =
        if (names.size < 2) {
            names.joinToString()
        } else {
            names.dropLast(1).joinToString(", ") + " and " + names.last()
        }

    private val UNITS = mapOf(
        "DAILY" to "day",
        "WEEKLY" to "week",
        "MONTHLY" to "month",
        "YEARLY" to "year",
    )

    private class Parts(private val values: Map<String, String>) {
        val unit = values.getValue("FREQ")
        val interval = values["INTERVAL"]?.toInt() ?: 1

        operator fun get(name: String): String? = values[name]

        fun list(name: String): List<String> =
            values[name]?.split(',').orEmpty()

        fun only(vararg names: String) = values.keys.all { it in names }
    }

    /** Null if [rule] is not one the server would have sent. */
    private fun partsOf(rule: String): Parts? {
        val values = rule.split(';').associate {
            it.substringBefore('=') to it.substringAfter('=', "")
        }
        val interval = values["INTERVAL"]
        return if (
            values["FREQ"] !in UNITS
            || (interval != null && (interval.toIntOrNull() ?: 0) < 1)
        ) {
            null
        } else {
            Parts(values)
        }
    }
}

/** The reminders the editor offers, and a reminder in words, both as
 * the web app has them. */
object ReminderPresets {
    private const val DAY = 1440

    /** The latest a reminder may be before the due date, in days. */
    const val MAX_DAYS_BEFORE = 365

    /** Minutes from the due time that fit an item due at [dueTime]:
     * those before the due time only if it has one. */
    fun offsets(dueTime: LocalTime?): List<Int> {
        val relative = if (dueTime == null) {
            emptyList()
        } else {
            listOf(0, -15, -30, -60, -DAY)
        }
        val clock = if (!onAWholeMinute(dueTime)) {
            emptyList()
        } else {
            val nine = LocalTime.of(9, 0)
            listOf(
                at(0, nine, dueTime),
                at(1, LocalTime.of(18, 0), dueTime),
                at(1, nine, dueTime),
                at(7, nine, dueTime),
            )
        }
        return (relative + clock).distinct()
    }

    /** The offset of a reminder at [clock], [daysBefore] the due
     * day. An item with no due time counts as due at 00:00. */
    fun at(daysBefore: Int, clock: LocalTime, dueTime: LocalTime?): Int =
        minutes(clock) - daysBefore * DAY - (dueTime?.let { minutes(it) } ?: 0)

    /** Offsets are whole minutes, so one by the clock needs the due
     * time to be. */
    fun onAWholeMinute(dueTime: LocalTime?): Boolean =
        dueTime == null || dueTime.toSecondOfDay() % 60 == 0

    /** The offset as a choice in the menu: by the clock for the
     * presets by the clock, whatever the item's due time. */
    fun choice(offset: Int, dueTime: LocalTime?): String =
        if (dueTime != null && offset in listOf(0, -15, -30, -60, -DAY)) {
            fromDueTime(offset)
        } else {
            byTheClock(offset + (dueTime?.let { minutes(it) } ?: 0))
        }

    /** When a reminder fires, from its offset: by the clock for an
     * item with no due time, from the due time for one that has
     * it. */
    fun words(offset: Int, dueTime: LocalTime?): String =
        if (dueTime == null) byTheClock(offset) else fromDueTime(offset)

    private fun byTheClock(minutes: Int): String {
        val day = Math.floorDiv(minutes, DAY)
        val clock = Math.floorMod(minutes, DAY)
        val which = when {
            day == 0 -> "on the due day"
            day == -1 -> "the day before"
            day == 1 -> "the day after"
            day < 0 -> "${-day} days before"
            else -> "$day days after"
        }
        return "%02d:%02d %s".format(Locale.ROOT, clock / 60, clock % 60, which)
    }

    private fun fromDueTime(minutes: Int): String {
        if (minutes == 0) {
            return "At the due time"
        }

        val size = Math.abs(minutes)
        val parts = listOf(
            size / DAY to "day",
            size % DAY / 60 to "hour",
            size % 60 to "minute",
        ).filter { it.first > 0 }
            .joinToString(" ") { (n, unit) -> "$n $unit" + if (n == 1) "" else "s" }
        return "$parts ${if (minutes < 0) "before" else "after"} the due time"
    }

    private fun minutes(time: LocalTime): Int = time.hour * 60 + time.minute
}
