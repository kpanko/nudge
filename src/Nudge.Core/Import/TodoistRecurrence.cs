using System.Globalization;
using System.Text.RegularExpressions;

namespace Nudge.Core.Import;

/// <summary>
/// What a Todoist repeating due string means in Nudge's terms.
/// </summary>
/// <param name="Rule">The rule, within Nudge's RRULE subset.</param>
/// <param name="Mode">Fixed schedule for <c>every</c>, after
/// completion for <c>every!</c> and <c>after</c>.</param>
/// <param name="Start">The date in a <c>starting</c> clause, if
/// any. The importer anchors the series on the item's due date; this
/// is only for checking and reporting.</param>
/// <param name="Time">The time in an <c>at</c> clause, if any. It is
/// the item's due time, not part of the rule.</param>
public sealed record TodoistRepeat(
    RecurrenceRule Rule,
    RecurrenceMode Mode,
    DateOnly? Start,
    TimeOnly? Time);

/// <summary>
/// Either a translated <see cref="TodoistRepeat"/> or the reason the
/// string could not be translated.
/// </summary>
public sealed record TodoistRepeatResult(
    TodoistRepeat? Repeat,
    string? Refusal)
{
    public bool Succeeded => Repeat is not null;

    internal static TodoistRepeatResult Refuse(string reason) =>
        new(null, reason);
}

/// <summary>
/// Translates Todoist's English recurrence strings ("every other
/// friday", "every! 3 months at 10:00", "every 2nd sunday in may
/// starting on 2026-05-10") into a Nudge <see cref="RecurrenceRule"/>
/// and <see cref="RecurrenceMode"/>. Anything outside the forms
/// below is refused with a reason rather than guessed at:
/// <list type="bullet">
/// <item><c>daily</c>, <c>everyday</c>, <c>weekly</c>,
/// <c>monthly</c>, <c>quarterly</c>, <c>yearly</c>,
/// <c>annually</c>;</item>
/// <item><c>every [N | other] day|week|month|quarter|year</c>,
/// and the same
/// after <c>every!</c> or <c>after</c> (counted from
/// completion);</item>
/// <item><c>every weekday</c> or <c>workday</c>;</item>
/// <item><c>every mon, wed and fri</c>, <c>every other
/// fri</c>;</item>
/// <item><c>every first|2nd|...|last friday [of the month]
/// [in may]</c>;</item>
/// <item><c>every 15th</c>, <c>every 1st and 15th</c>, <c>every
/// last day</c> (of the month);</item>
/// <item><c>every april 1</c> or <c>every 1 april</c>;</item>
/// <item>then, in any order: <c>at 8pm</c> or <c>at 17:30</c>,
/// <c>starting [on] DATE</c> or <c>from DATE</c>, <c>ending [on]
/// DATE</c> or <c>until DATE</c>.</item>
/// </list>
/// Dates are <c>yyyy-mm-dd</c>, or two numbers and a four-digit
/// year with slashes, read month first or day first as the Todoist
/// account's date format says. Forms whose meaning in Todoist is not
/// documented (<c>every weekend</c>, <c>every other</c> with several
/// days) are refused.
/// </summary>
public static partial class TodoistRecurrence
{
    private static readonly string[] DayNames =
        ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];

    private static readonly string[] DayCodes =
        ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];

    private static readonly string[] MonthNames =
    [
        "jan", "feb", "mar", "apr", "may", "jun",
        "jul", "aug", "sep", "oct", "nov", "dec",
    ];

    /// <summary>Translates one due string.</summary>
    /// <param name="text">The due's <c>string</c> as Todoist gives
    /// it, English only.</param>
    /// <param name="monthFirstDates">How to read a date such as
    /// 01/02/2026 in a <c>starting</c> or <c>ending</c> clause: true
    /// for month first (Todoist's <c>date_format</c> 1), false for
    /// day first (0).</param>
    public static TodoistRepeatResult Translate(
        string text,
        bool monthFirstDates = true)
    {
        ArgumentNullException.ThrowIfNull(text);

        var body = Normalize(text);
        if (body.Length == 0)
        {
            return TodoistRepeatResult.Refuse("The string is empty.");
        }

        DateOnly? start = null;
        DateOnly? end = null;
        TimeOnly? time = null;
        while (true)
        {
            var match = TrailingClause().Match(body);
            if (!match.Success)
            {
                break;
            }

            // "starting on" and "ending on" go by their first word.
            var word = match.Groups["word"].Value.Split(' ')[0];
            var value = match.Groups["value"].Value;
            body = body[..match.Index].TrimEnd();
            if (word == "at")
            {
                if (time is not null)
                {
                    return TodoistRepeatResult.Refuse(
                        "It has more than one time.");
                }

                time = ParseTime(value);
                if (time is null)
                {
                    return TodoistRepeatResult.Refuse(
                        $"The time '{value}' is not understood.");
                }

                continue;
            }

            var date = ParseDate(value, monthFirstDates);
            if (date is null)
            {
                return TodoistRepeatResult.Refuse(
                    $"The date '{value}' is not understood.");
            }

            var isStart = word is "starting" or "from";
            if ((isStart ? start : end) is not null)
            {
                return TodoistRepeatResult.Refuse(
                    $"It has more than one {(isStart ? "start" : "end")}"
                    + " date.");
            }

            if (isStart)
            {
                start = date;
            }
            else
            {
                end = date;
            }
        }

        var (rrule, mode, refusal) = TranslateBody(body);
        if (rrule is null)
        {
            return TodoistRepeatResult.Refuse(refusal!);
        }

        if (end is { } until)
        {
            if (start is { } from && until < from)
            {
                return TodoistRepeatResult.Refuse(
                    "It ends before it starts.");
            }

            rrule += ";UNTIL=" + until.ToString(
                "yyyyMMdd",
                CultureInfo.InvariantCulture);
        }

        RecurrenceRule rule;
        try
        {
            rule = RecurrenceRule.Parse(rrule);
        }
        catch (FormatException e)
        {
            return TodoistRepeatResult.Refuse(e.Message);
        }

        return new TodoistRepeatResult(
            new TodoistRepeat(rule, mode, start, time),
            null);
    }

    private static (string? Rule, RecurrenceMode Mode, string? Refusal)
        TranslateBody(string body)
    {
        const RecurrenceMode Fixed = RecurrenceMode.FixedSchedule;
        const RecurrenceMode After = RecurrenceMode.AfterCompletion;

        var plain = PlainWord().Match(body);
        if (plain.Success)
        {
            var freq = plain.Groups[1].Value switch
            {
                "daily" or "everyday" => "FREQ=DAILY",
                "weekly" => "FREQ=WEEKLY",
                "monthly" => "FREQ=MONTHLY",
                "quarterly" => "FREQ=MONTHLY;INTERVAL=3",
                _ => "FREQ=YEARLY",
            };
            return (freq, Fixed, null);
        }

        var head = Head().Match(body);
        if (!head.Success)
        {
            return (null, Fixed,
                "It does not start with 'every', 'every!' or 'after'.");
        }

        var counted = head.Groups[1].Value != "every";
        var rest = body[head.Length..].Trim();

        if (Quarter().IsMatch(rest))
        {
            return ("FREQ=MONTHLY;INTERVAL=3", counted ? After : Fixed,
                null);
        }

        var units = Units().Match(rest);
        if (units.Success)
        {
            var count = units.Groups[1].Value;
            var interval = count switch
            {
                "" => 1,
                "other" => 2,
                _ => int.TryParse(
                        count,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var n)
                    ? n
                    : 0,
            };
            if (interval < 1)
            {
                return (null, Fixed,
                    $"The interval '{count}' is not understood.");
            }

            var freq = units.Groups[2].Value switch
            {
                "day" => "DAILY",
                "week" => "WEEKLY",
                "month" => "MONTHLY",
                _ => "YEARLY",
            };
            var rule = "FREQ=" + freq;
            if (interval != 1)
            {
                rule += ";INTERVAL=" + interval.ToString(
                    CultureInfo.InvariantCulture);
            }

            return (rule, counted ? After : Fixed, null);
        }

        if (counted)
        {
            return (null, Fixed,
                "Counted from completion is only understood with a"
                + " number of days, weeks, months or years.");
        }

        if (Weekdays().IsMatch(rest))
        {
            return ("FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", Fixed, null);
        }

        if (Weekend().IsMatch(rest))
        {
            // Todoist reads "weekend" alone as Saturday; what it does
            // with "every weekend" is not documented.
            return (null, Fixed,
                "'every weekend' is ambiguous; give the days.");
        }

        var days = DayList().Match(rest);
        if (days.Success)
        {
            var codes = days.Groups["day"].Captures
                .Select(c => DayCode(c.Value)!)
                .Distinct()
                .ToArray();
            var rule = "FREQ=WEEKLY";
            if (days.Groups["other"].Success)
            {
                if (codes.Length > 1)
                {
                    // Todoist documents "every other" with one day.
                    return (null, Fixed,
                        "'every other' with several days is not"
                        + " supported.");
                }

                rule += ";INTERVAL=2";
            }

            return (rule + ";BYDAY=" + string.Join(',', codes),
                Fixed, null);
        }

        var nth = NthWeekday().Match(rest);
        if (nth.Success)
        {
            var ordinal = Ordinal(nth.Groups["nth"].Value);
            var code = DayCode(nth.Groups["day"].Value)!;
            var byDay = ";BYDAY=" + ordinal.ToString(
                CultureInfo.InvariantCulture) + code;
            if (nth.Groups["month"].Success)
            {
                var month = MonthNumber(nth.Groups["month"].Value);
                return ($"FREQ=YEARLY;BYMONTH={month}{byDay}",
                    Fixed, null);
            }

            return ("FREQ=MONTHLY" + byDay, Fixed, null);
        }

        var monthDays = MonthDays().Match(rest);
        if (monthDays.Success)
        {
            var list = new List<int>();
            foreach (Capture c in monthDays.Groups["d"].Captures)
            {
                list.Add(int.Parse(c.Value, CultureInfo.InvariantCulture));
            }

            if (monthDays.Groups["last"].Success)
            {
                list.Add(-1);
            }

            if (list.Any(d => d is 0 or > 31))
            {
                return (null, Fixed, "A day of the month is not valid.");
            }

            return ("FREQ=MONTHLY;BYMONTHDAY="
                + string.Join(',', list.Distinct()), Fixed, null);
        }

        var date = MonthAndDay().Match(rest);
        if (date.Success)
        {
            var month = MonthNumber(date.Groups["month"].Value);
            var day = int.Parse(
                date.Groups["day"].Value,
                CultureInfo.InvariantCulture);
            // 2000 is a leap year, so 29 February is allowed.
            if (day < 1 || day > DateTime.DaysInMonth(2000, month))
            {
                return (null, Fixed, "The day of the month is not valid.");
            }

            return ($"FREQ=YEARLY;BYMONTH={month};BYMONTHDAY={day}",
                Fixed, null);
        }

        return (null, Fixed, "This repeat pattern is not supported.");
    }

    /// <summary>Lower case, commas and runs of spaces made single
    /// spaces, and "8 pm" joined up as "8pm".</summary>
    private static string Normalize(string text)
    {
        var lower = text.Trim().ToLowerInvariant().Replace(',', ' ');
        var single = Spaces().Replace(lower, " ").Trim();
        return SpacedHalfDay().Replace(single, "$1$2");
    }

    private static TimeOnly? ParseTime(string value)
    {
        if (value is "noon")
        {
            return new TimeOnly(12, 0);
        }

        if (value is "midnight")
        {
            return new TimeOnly(0, 0);
        }

        var m = TimeValue().Match(value);
        if (!m.Success)
        {
            return null;
        }

        var hour = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture);
        var minute = m.Groups["m"].Success
            ? int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture)
            : 0;
        var half = m.Groups["ampm"].Value;
        if (half.Length > 0)
        {
            if (hour is < 1 or > 12)
            {
                return null;
            }

            hour %= 12;
            if (half == "pm")
            {
                hour += 12;
            }
        }
        else if (!m.Groups["m"].Success)
        {
            // A bare number such as "at 9" is ambiguous.
            return null;
        }

        return hour <= 23 && minute <= 59
            ? new TimeOnly(hour, minute)
            : null;
    }

    private static DateOnly? ParseDate(
        string value,
        bool monthFirst)
    {
        if (DateOnly.TryParseExact(
                value,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var iso))
        {
            return iso;
        }

        var m = NumericDate().Match(value);
        if (!m.Success)
        {
            return null;
        }

        var a = int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture);
        var b = int.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture);
        var year = int.Parse(
            m.Groups["y"].Value,
            CultureInfo.InvariantCulture);
        var (month, day) = monthFirst ? (a, b) : (b, a);
        if (year is < 1 or > 9999
            || month is < 1 or > 12
            || day < 1
            || day > DateTime.DaysInMonth(year, month))
        {
            return null;
        }

        return new DateOnly(year, month, day);
    }

    private static string? DayCode(string name)
    {
        var index = Array.IndexOf(DayNames, name[..3]);
        return index < 0 ? null : DayCodes[index];
    }

    private static int MonthNumber(string name) =>
        Array.IndexOf(MonthNames, name[..3]) + 1;

    private static int Ordinal(string word) => word switch
    {
        "first" or "1st" => 1,
        "second" or "2nd" => 2,
        "third" or "3rd" => 3,
        "fourth" or "4th" => 4,
        "fifth" or "5th" => 5,
        _ => -1,
    };

    private const string DayPattern =
        "(?:sun(?:day)?|mon(?:day)?|tue(?:s(?:day)?)?"
        + "|wed(?:nesday)?|thu(?:r(?:s(?:day)?)?)?|fri(?:day)?"
        + "|sat(?:urday)?)";

    private const string MonthPattern =
        "(?:jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may"
        + "|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?"
        + "|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)";

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"([0-9]) (am|pm)(?![a-z])")]
    private static partial Regex SpacedHalfDay();

    [GeneratedRegex(
        @"\s(?<word>at|starting(?:\s+on)?|from|ending(?:\s+on)?|until)"
        + @"\s+(?<value>\S+)$")]
    private static partial Regex TrailingClause();

    [GeneratedRegex(
        @"^(daily|everyday|weekly|monthly|quarterly|yearly|annually)$")]
    private static partial Regex PlainWord();

    [GeneratedRegex(@"^(every!|every|after)(?=\s|$)")]
    private static partial Regex Head();

    [GeneratedRegex(@"^(?:([0-9]+|other)\s+)?(day|week|month|year)s?$")]
    private static partial Regex Units();

    [GeneratedRegex(@"^(?:weekday|workday)s?$")]
    private static partial Regex Weekdays();

    [GeneratedRegex(@"^quarter$")]
    private static partial Regex Quarter();

    [GeneratedRegex(@"^weekends?$")]
    private static partial Regex Weekend();

    [GeneratedRegex(
        @"^(?:(?<other>other)\s+)?(?<day>" + DayPattern + @")s?"
        + @"(?:\s+(?:and\s+|&\s+)?(?<day>" + DayPattern + @")s?)*$")]
    private static partial Regex DayList();

    [GeneratedRegex(
        @"^(?<nth>first|second|third|fourth|fifth|last|1st|2nd|3rd"
        + @"|4th|5th)\s+(?<day>" + DayPattern + @")"
        + @"(?:\s+of\s+(?:the|every)\s+month)?"
        + @"(?:\s+(?:in|of)\s+(?<month>" + MonthPattern + @"))?$")]
    private static partial Regex NthWeekday();

    [GeneratedRegex(
        @"^(?:(?:(?<d>[0-9]{1,2})(?:st|nd|rd|th))"
        + @"(?:\s+(?:and\s+)?(?<d>[0-9]{1,2})(?:st|nd|rd|th))*"
        + @"(?:\s+(?:and\s+)?(?<last>last\s+day))?"
        + @"|(?<last>last\s+day))"
        + @"(?:\s+of\s+(?:the|every)\s+month)?$")]
    private static partial Regex MonthDays();

    [GeneratedRegex(
        @"^(?:(?<month>" + MonthPattern + @")\s+(?<day>[0-9]{1,2})"
        + @"(?:st|nd|rd|th)?"
        + @"|(?<day>[0-9]{1,2})(?:st|nd|rd|th)?\s+(?:of\s+)?"
        + @"(?<month>" + MonthPattern + @"))$")]
    private static partial Regex MonthAndDay();

    [GeneratedRegex(
        @"^(?<h>[0-9]{1,2})(?::(?<m>[0-9]{2}))?(?<ampm>am|pm)?$")]
    private static partial Regex TimeValue();

    [GeneratedRegex(
        @"^(?<a>[0-9]{1,2})/(?<b>[0-9]{1,2})/(?<y>[0-9]{4})$")]
    private static partial Regex NumericDate();
}
