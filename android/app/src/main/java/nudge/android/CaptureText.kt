package nudge.android

import java.time.DayOfWeek
import java.time.LocalDate
import java.util.regex.Matcher
import java.util.regex.Pattern

/** A project or context a quick add can name, by its name. */
data class CaptureName(val id: String, val name: String)

/** A stretch of the typed text read as something other than the
 * title, from [start] up to but not including [end]. */
data class CaptureMark(val kind: Kind, val start: Int, val end: Int) {
    enum class Kind { DATE, PROJECT, CONTEXT, PRIORITY, DEADLINE }
}

/** What a quick-add line asks for. [priority] is the API's word
 * (high, medium, low or none); [repeatRule] is RRULE text on a fixed
 * schedule, starting [repeatStart]. [marks] are the places in the
 * line as typed of the words read, for the field to highlight. */
data class Captured(
    val title: String,
    val due: LocalDate? = null,
    val repeatRule: String? = null,
    val repeatStart: LocalDate? = null,
    val project: CaptureName? = null,
    val contexts: List<CaptureName> = emptyList(),
    val priority: String? = null,
    val deadline: LocalDate? = null,
    val marks: List<CaptureMark> = emptyList(),
    /** The date words read, as typed, and whether they were at the
     * end: what a dismissal of them names. */
    val dateText: String? = null,
    val dateAtEnd: Boolean = false,
) {
    /** What to keep so that the date words read now stay text. */
    val dismissal: String?
        get() = dateText?.let { if (dateAtEnd) CaptureText.END_MARK + it else it }

    val hasDate: Boolean get() = due != null || repeatRule != null
}

/**
 * Reads a quick-add line as the server's capture box reads it
 * (CapturePhrase and CaptureTokens in Nudge.Web): Todoist's tokens
 * anywhere in the line (#project, @context, p1 to p4, {deadline}),
 * then the date words at the start or the end of what is left. The
 * patterns are the server's, and testdata/capture-cases.json holds
 * both sides to the same answers. See DECISIONS.md, 2026-12-21.
 */
object CaptureText {
    private const val DAYS =
        "sunday|monday|tuesday|wednesday|thursday|friday|saturday"
    private const val GAP = "[ \\t]+"
    private const val TITLE_START =
        "[^\\t\\n\\x0B\\f\\r \\u0085\\u00A0\\u1680\\u2000-\\u200A" +
            "\\u2028\\u2029\\u202F\\u205F\\u3000\\uFEFF]"
    private const val END = "[ \\t]*(?![\\s\\S])"
    private const val BODY =
        "(?:every" + GAP + "(?:day|weekday|month|year|" + DAYS +
            "|(?:week|2" + GAP + "weeks)(?:" + GAP + "on" + GAP + "(?:" + DAYS +
            "))?|(?:3|6)" + GAP + "months)|today|tomorrow|" + DAYS + ")"
    private const val CONNECTORS =
        "after|before|other|and|or|every|next|this|last|until|by|from" +
            "|to|of|weeks?|days?|months?|years?"
    private const val HOLIDAYS =
        "black|cyber|good|giving|super|palm|ash|easter|holy"

    /** A dismissal of words at the end starts with this, as on the
     * server (CapturePhrase.EndMark). */
    const val END_MARK = "end:"

    private val opening = Pattern.compile("^" + BODY + "(?=" + GAP + TITLE_START + ")")

    private val closing = Pattern.compile(
        "(?:^|[ \\t])" +
            "(?!(?:" + CONNECTORS + "|on(?=" + GAP +
            "(?:next" + GAP + ")?(?:" + DAYS + ")))" + GAP +
            "|(?:" + HOLIDAYS + ")" + GAP + "(?:" + DAYS + ")" +
            "(?=" + END + "))" +
            "(?=[^ \\t]*" + TITLE_START + ")[^ \\t]+" +
            GAP +
            "(?<words>" + BODY +
            "|(?:on" + GAP + ")?(?:next" + GAP + ")?(?:" + DAYS + "))" +
            "(?=" + END + ")",
    )

    private val onDay = Pattern.compile("^on" + GAP)
    private val nextDay = Pattern.compile("^next" + GAP + "(?<day>" + DAYS + ")$")
    private val repeating = Pattern.compile(
        "^every" + GAP + "(?:" +
            "(?<unit>day|weekday|month|year)" +
            "|(?<day>" + DAYS + ")" +
            "|(?<weeks>week|2" + GAP + "weeks)(?:" + GAP + "on" + GAP + "(?<onday>" + DAYS + "))?" +
            "|(?<months>3|6)" + GAP + "months" +
            ")$",
    )
    private val dayWords = Pattern.compile(
        "^(?:today|tomorrow|(?:next[ \\t]+)?(?:" + DAYS + "))$",
    )

    private fun isBlank(c: Char) = c == ' ' || c == '\t'

    private fun endsWord(text: String, end: Int) = end == text.length || isBlank(text[end])

    /** A to Z lowered, every other character as it is. */
    fun asciiLower(text: String): String =
        String(CharArray(text.length) { i -> text[i].let { if (it in 'A'..'Z') it + 32 else it } })

    private fun trim(text: String) = text.trim(' ', '\t')

    private class Token(
        val kind: CaptureMark.Kind,
        val start: Int,
        val end: Int,
        val name: CaptureName? = null,
        val priority: String? = null,
        val deadline: LocalDate? = null,
    )

    /**
     * Reads [typed], as typed (it is trimmed here), against the
     * owner's [today]. [dismissed] is date words the owner said are
     * not a date (after [END_MARK] for words at the end), or null.
     */
    fun read(
        typed: String,
        today: LocalDate,
        projects: List<CaptureName>,
        contexts: List<CaptureName>,
        dismissed: String? = null,
    ): Captured {
        val cut = cut(typed, today, projects, contexts)
        val tokens = cut.tokens
        val lead = cut.lead
        if (tokens.isEmpty()) {
            return readDates(cut.rest, cut.map, today, dismissed, lead, emptyList())
        }

        var project: CaptureName? = null
        var priority: String? = null
        var deadline: LocalDate? = null
        val named = mutableListOf<CaptureName>()
        for (token in tokens) {
            when (token.kind) {
                CaptureMark.Kind.PROJECT -> project = token.name
                CaptureMark.Kind.CONTEXT ->
                    if (named.none { it.id == token.name!!.id }) named += token.name!!
                CaptureMark.Kind.PRIORITY -> priority = token.priority
                CaptureMark.Kind.DEADLINE -> deadline = token.deadline
                CaptureMark.Kind.DATE -> {}
            }
        }

        val marks = tokens.map { CaptureMark(it.kind, it.start + lead, it.end + lead) }
        return readDates(cut.rest, cut.map, today, dismissed, lead, marks).copy(
            project = project,
            contexts = named,
            priority = priority,
            deadline = deadline,
        )
    }

    /** A trimmed line, its tokens, and the text left once they are
     * cut out (trimmed), with [map] giving the place in [text] of
     * each of its characters; [lead] is the blanks trimmed off the
     * front of the line as typed. A line that would be left with no
     * title keeps all its words, with no tokens. */
    private class Cut(
        val text: String,
        val lead: Int,
        val tokens: List<Token>,
        val rest: String,
        val map: List<Int>,
    )

    private fun cut(
        typed: String,
        today: LocalDate,
        projects: List<CaptureName>,
        contexts: List<CaptureName>,
    ): Cut {
        val lead = typed.length - typed.trimStart(' ', '\t').length
        val text = trim(typed)
        val lowered = asciiLower(text)
        val tokens = mutableListOf<Token>()
        var i = 0
        while (i < text.length) {
            val token = if (i == 0 || isBlank(text[i - 1])) {
                tokenAt(text, lowered, i, projects, contexts, today)
            } else {
                null
            }
            if (token == null) {
                i++
            } else {
                tokens += token
                i = token.end
            }
        }

        // Each token goes with the blanks after it or, at the end,
        // before it.
        val keep = BooleanArray(text.length) { true }
        for (token in tokens) {
            var start = token.start
            var end = token.end
            while (end < text.length && isBlank(text[end])) end++
            if (end == text.length) {
                while (start > 0 && isBlank(text[start - 1])) start--
            }
            for (k in start until end) keep[k] = false
        }
        val kept = StringBuilder()
        val map = mutableListOf<Int>()
        for (k in text.indices) {
            if (keep[k]) {
                kept.append(text[k])
                map += k
            }
        }
        val all = kept.toString()
        val restLead = all.length - all.trimStart(' ', '\t').length
        val rest = trim(all)
        if (tokens.isEmpty() || rest.isEmpty()) {
            return Cut(text, lead, emptyList(), text, text.indices.toList())
        }
        return Cut(text, lead, tokens, rest, map.subList(restLead, restLead + rest.length))
    }

    private fun tokenAt(
        text: String,
        lowered: String,
        i: Int,
        projects: List<CaptureName>,
        contexts: List<CaptureName>,
        today: LocalDate,
    ): Token? = when (text[i]) {
        '#' -> named(text, lowered, i, projects, CaptureMark.Kind.PROJECT)
        '@' -> named(text, lowered, i, contexts, CaptureMark.Kind.CONTEXT)
        'p', 'P' ->
            if (i + 1 < text.length && text[i + 1] in '1'..'4' && endsWord(text, i + 2)) {
                Token(
                    CaptureMark.Kind.PRIORITY,
                    i,
                    i + 2,
                    priority = when (text[i + 1]) {
                        '1' -> "high"
                        '2' -> "medium"
                        '3' -> "low"
                        else -> "none"
                    },
                )
            } else {
                null
            }
        '{' -> deadlineAt(text, lowered, i, today)
        else -> null
    }

    /** The longest name after the mark at [i] that ends a word. */
    private fun named(
        text: String,
        lowered: String,
        i: Int,
        names: List<CaptureName>,
        kind: CaptureMark.Kind,
    ): Token? {
        var best: CaptureName? = null
        for (name in names) {
            val wanted = asciiLower(name.name)
            val end = i + 1 + wanted.length
            if (wanted.isNotEmpty() &&
                end <= text.length &&
                (best == null || wanted.length > best.name.length) &&
                lowered.startsWith(wanted, i + 1) &&
                endsWord(text, end)
            ) {
                best = name
            }
        }
        return best?.let { Token(kind, i, i + 1 + it.name.length, name = it) }
    }

    private fun deadlineAt(text: String, lowered: String, i: Int, today: LocalDate): Token? {
        val close = text.indexOf('}', i + 1)
        if (close < 0 || !endsWord(text, close + 1)) {
            return null
        }
        val words = trim(lowered.substring(i + 1, close))
        return if (dayWords.matcher(words).matches()) {
            Token(CaptureMark.Kind.DEADLINE, i, close + 1, deadline = day(words, today))
        } else {
            null
        }
    }

    /** The date words of [rest] (trimmed, tokens cut out), with
     * [map] giving each character's place in the trimmed line and
     * [lead] the blanks before it. */
    private fun readDates(
        rest: String,
        map: List<Int>,
        today: LocalDate,
        dismissed: String?,
        lead: Int,
        marks: List<CaptureMark>,
    ): Captured {
        val dismissedAtEnd = dismissal(rest, dismissed)
        val lowered = asciiLower(rest)
        fun dateMarks(from: Int, to: Int): List<CaptureMark> {
            val out = mutableListOf<CaptureMark>()
            for (k in from until to) {
                val at = map[k] + lead
                val last = out.lastOrNull()
                if (last != null && last.end == at) {
                    out[out.size - 1] = last.copy(end = at + 1)
                } else {
                    out += CaptureMark(CaptureMark.Kind.DATE, at, at + 1)
                }
            }
            return out
        }

        val end = closing.matcher(lowered)
        if (end.find()) {
            if (dismissedAtEnd == true) {
                return Captured(rest, marks = marks)
            }
            val from = end.start("words")
            return parse(end.group("words")!!, trim(rest.substring(0, from)), today).copy(
                marks = (marks + dateMarks(from, end.end("words"))).sortedBy { it.start },
                dateText = rest.substring(from, end.end("words")),
                dateAtEnd = true,
            )
        }

        val start = opening.matcher(lowered)
        if (start.find() && dismissedAtEnd != false) {
            return parse(start.group(), trim(rest.substring(start.end())), today).copy(
                marks = (marks + dateMarks(0, start.end())).sortedBy { it.start },
                dateText = rest.substring(0, start.end()),
            )
        }

        return Captured(rest, marks = marks)
    }

    /** Whether [dismissed] still names date words at their end of
     * [typed] once its tokens are cut out, as the web's box checks
     * (CapturePhrase.StillDismissed). False when there is none. */
    fun stillDismissed(
        typed: String,
        dismissed: String?,
        projects: List<CaptureName>,
        contexts: List<CaptureName>,
    ): Boolean {
        if (dismissed == null) {
            return false
        }
        // Whether a word is a token does not hang on the day.
        return dismissal(cut(typed, ANYDAY, projects, contexts).rest, dismissed) != null
    }

    private val ANYDAY: LocalDate = LocalDate.of(2000, 1, 3)

    /** As CapturePhrase.Dismissal: false if the words dismissed are
     * still at the start, true at the end, null if neither. */
    private fun dismissal(text: String, dismissed: String?): Boolean? {
        if (dismissed == null) {
            return null
        }
        val atEnd = dismissed.startsWith(END_MARK)
        val words = asciiLower(trim(if (atEnd) dismissed.substring(END_MARK.length) else dismissed))
        val start = asciiLower(text.trimStart(' ', '\t'))
        if (words.isEmpty()) {
            return null
        }
        if (!atEnd &&
            start.startsWith(words) &&
            (start.length == words.length || isBlank(start[words.length]))
        ) {
            return false
        }
        val all = start.trimEnd(' ', '\t')
        val still = atEnd &&
            all.length > words.length &&
            all.endsWith(words) &&
            isBlank(all[all.length - words.length - 1])
        return if (still) true else null
    }

    private fun parse(phrase: String, title: String, today: LocalDate): Captured {
        val m = repeating.matcher(phrase)
        if (m.matches()) {
            val (rule, start) = ruleOf(m, today)
            return Captured(title, repeatRule = rule, repeatStart = start)
        }
        return Captured(title, due = day(phrase, today))
    }

    private fun ruleOf(m: Matcher, today: LocalDate): Pair<String, LocalDate> {
        m.group("months")?.let { return "FREQ=MONTHLY;INTERVAL=$it" to today }
        m.group("unit")?.let { unit ->
            return when (unit) {
                "day" -> "FREQ=DAILY" to today
                "weekday" -> "FREQ=DAILY;BYDAY=MO,TU,WE,TH,FR" to firstWeekday(today)
                "month" -> "FREQ=MONTHLY" to today
                else -> "FREQ=YEARLY" to today
            }
        }
        val dayName = m.group("day") ?: m.group("onday")
        val day = dayName?.let { DayOfWeek.valueOf(it.uppercase()) } ?: today.dayOfWeek
        val everyTwo = m.group("weeks")?.startsWith('2') == true
        val code = day.name.substring(0, 2)
        return (
            if (everyTwo) "FREQ=WEEKLY;INTERVAL=2;BYDAY=$code" else "FREQ=WEEKLY;BYDAY=$code"
            ) to nextOnOrAfter(today, day)
    }

    /** The day that day words name: today, tomorrow, a weekday, "on"
     * a weekday or "next" and a weekday; lowered from A to Z. */
    fun day(words: String, today: LocalDate): LocalDate {
        val word = onDay.matcher(words).replaceFirst("")
        if (word == "today") {
            return today
        }
        if (word == "tomorrow") {
            return today.plusDays(1)
        }
        val next = nextDay.matcher(word)
        if (next.matches()) {
            val day = DayOfWeek.valueOf(next.group("day")!!.uppercase())
            return nextOnOrAfter(today.plusDays(1), day).plusDays(7)
        }
        return nextOnOrAfter(today, DayOfWeek.valueOf(word.uppercase()))
    }

    private fun firstWeekday(today: LocalDate): LocalDate = when (today.dayOfWeek) {
        DayOfWeek.SATURDAY -> today.plusDays(2)
        DayOfWeek.SUNDAY -> today.plusDays(1)
        else -> today
    }

    private fun nextOnOrAfter(today: LocalDate, day: DayOfWeek): LocalDate =
        today.plusDays(((day.value - today.dayOfWeek.value + 7) % 7).toLong())

    /** The name being typed after # or @ just before [caret], with
     * the names that fit it, or null: the mark starts the line or
     * follows a blank. */
    fun typedName(
        text: String,
        caret: Int,
        projects: List<CaptureName>,
        contexts: List<CaptureName>,
    ): TypedName? {
        for (i in caret - 1 downTo 0) {
            val c = text[i]
            if ((c == '#' || c == '@') && (i == 0 || isBlank(text[i - 1]))) {
                val query = asciiLower(text.substring(i + 1, caret))
                val names = if (c == '#') projects else contexts
                val starts = names.filter { asciiLower(it.name).startsWith(query) }
                val within = if (query.contains(' ')) {
                    emptyList()
                } else {
                    names.filter {
                        val lower = asciiLower(it.name)
                        !lower.startsWith(query) && lower.contains(query)
                    }
                }
                val fits = (starts + within).take(8)
                if (fits.isEmpty() || (fits.size == 1 && asciiLower(fits[0].name) == query)) {
                    return null
                }
                // What is replaced runs on to the end of the word, so
                // a name chosen inside one leaves no tail after it.
                var end = caret
                while (end < text.length && !isBlank(text[end])) end++
                // A whole name already written there, spaces and all,
                // is replaced too: "#H|ome Repairs" is one name.
                val kind = if (c == '#') CaptureMark.Kind.PROJECT else CaptureMark.Kind.CONTEXT
                val there = named(text, asciiLower(text), i, names, kind)
                if (there != null) end = maxOf(end, there.end)
                return TypedName(c, i, end, fits)
            }
        }
        return null
    }

    data class TypedName(val mark: Char, val start: Int, val end: Int, val fits: List<CaptureName>)
}
