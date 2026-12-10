using System.Globalization;
using System.Text.RegularExpressions;

namespace Nudge.Web.Components;

/// <summary>
/// The date words a picker's typed box reads (see DatePanel), after
/// Todoist's scheduler: today, tod, tomorrow, tom, a weekday or its
/// first three letters (the next one, today included, as a capture
/// reads it), "next friday" (the one a week after that), next week
/// (the coming Monday), this weekend (the coming Saturday), next
/// month, "in 3 days", "12 jan" or "jan 12" with an optional year,
/// yyyy-MM-dd, a day and month with slashes when they cannot be taken
/// either way (27/1), and no date or none. Case and extra spaces do
/// not matter.
/// </summary>
public static class DateText
{
    /// <summary>What a refused date says.</summary>
    public const string Refusal =
        "Not a date Nudge reads. Try tomorrow, fri or 12 Jan.";

    /// <summary>What a date with slashes that could be read either
    /// way says.</summary>
    public const string Ambiguous =
        "Day or month first? Write the month in words, as 3 Apr.";

    private const RegexOptions Options =
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    private static readonly Regex In = new(
        @"^(?:in|\+)\s*(?<n>[0-9]{1,3})\s*(?<unit>days?|weeks?|months?|d|w)$",
        Options);

    private static readonly Regex NextDay = new(
        @"^next\s+(?<day>[a-z]+)$",
        Options);

    // A weekday before the day is allowed, and must be the date's:
    // the box holds the chosen date as "Fri 11 Dec 2026" when it
    // opens. Digits are 0 to 9 only, as int.Parse reads them.
    private const string Weekday = @"^(?:(?<weekday>[a-z]{3,9})\.?,?\s+)?";

    private static readonly Regex DayMonth = new(
        Weekday + @"(?<day>[0-9]{1,2})(?:st|nd|rd|th)?\s+(?<month>[a-z]+)\.?"
            + @"(?:,?\s+(?<year>[0-9]{4}))?$",
        Options);

    private static readonly Regex MonthDay = new(
        Weekday + @"(?<month>[a-z]+)\.?\s+(?<day>[0-9]{1,2})(?:st|nd|rd|th)?"
            + @"(?:,?\s+(?<year>[0-9]{4}))?$",
        Options);

    private static readonly Regex Slashed = new(
        @"^(?<a>[0-9]{1,2})/(?<b>[0-9]{1,2})(?:/(?<year>[0-9]{4}))?$",
        Options);

    /// <summary>
    /// Reads typed words as of <paramref name="today"/>: true with the
    /// date, or with null for no date; false, with the reason in
    /// <paramref name="refusal"/>, for words it does not read. Empty
    /// is refused too, so that Enter in an empty box changes nothing.
    /// </summary>
    public static bool TryRead(
        string? text,
        DateOnly today,
        out DateOnly? date,
        out string refusal)
    {
        date = null;
        refusal = Refusal;
        var words = Regex.Replace(
            (text ?? "").Trim().ToLowerInvariant(),
            @"\s+",
            " ");
        switch (words)
        {
            case "":
                return false;
            case "no date" or "no due date" or "none":
                return true;
            case "today" or "tod":
                date = today;
                return true;
            case "tomorrow" or "tom" or "tmr":
                date = today.AddDays(1);
                return true;
            case "next week":
                date = Coming(today, DayOfWeek.Monday);
                return true;
            case "this weekend" or "weekend":
                date = Coming(today, DayOfWeek.Saturday);
                return true;
            case "next month":
                date = today.AddMonths(1);
                return true;
        }

        if (DayOf(words) is { } weekday)
        {
            date = OnOrAfter(today, weekday);
            return true;
        }

        var next = NextDay.Match(words);
        if (next.Success && DayOf(next.Groups["day"].Value) is { } later)
        {
            // As quick add reads it (see CapturePhrase): the one after
            // the next, counting from tomorrow.
            date = OnOrAfter(today.AddDays(1), later).AddDays(7);
            return true;
        }

        var inSome = In.Match(words);
        if (inSome.Success)
        {
            var n = Number(inSome.Groups["n"]);
            date = inSome.Groups["unit"].Value[0] switch
            {
                'd' => today.AddDays(n),
                'w' => today.AddDays(7 * n),
                _ => today.AddMonths(n),
            };
            return true;
        }

        if (DateOnly.TryParseExact(
                words,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var exact))
        {
            date = exact;
            return true;
        }

        if (Named(DayMonth.Match(words), today) is { } dayFirst)
        {
            date = dayFirst;
            return true;
        }

        if (Named(MonthDay.Match(words), today) is { } monthFirst)
        {
            date = monthFirst;
            return true;
        }

        return TrySlashed(words, today, ref date, ref refusal);
    }

    private static bool TrySlashed(
        string words,
        DateOnly today,
        ref DateOnly? date,
        ref string refusal)
    {
        var match = Slashed.Match(words);
        if (!match.Success)
        {
            return false;
        }

        var a = Number(match.Groups["a"]);
        var b = Number(match.Groups["b"]);
        int day;
        int month;
        if (a > 12 && b <= 12)
        {
            (day, month) = (a, b);
        }
        else if (b > 12 && a <= 12)
        {
            (day, month) = (b, a);
        }
        else if (a == b)
        {
            (day, month) = (a, a);
        }
        else
        {
            if (a <= 12 && b <= 12)
            {
                refusal = Ambiguous;
            }

            return false;
        }

        date = Day(match.Groups["year"], month, day, today);
        return date is not null;
    }

    /// <summary>A day and a month in words, and maybe a year.</summary>
    private static DateOnly? Named(
        Match match,
        DateOnly today)
    {
        if (!match.Success
            || (match.Groups["weekday"].Success
                && DayOf(match.Groups["weekday"].Value) is null))
        {
            return null;
        }

        var name = match.Groups["month"].Value;
        var month = name.Length < 3
            ? 0
            : Enumerable.Range(1, 12).FirstOrDefault(
                m => CultureInfo.InvariantCulture.DateTimeFormat
                    .GetMonthName(m)
                    .StartsWith(name, StringComparison.OrdinalIgnoreCase));
        if (month == 0)
        {
            return null;
        }

        var day = Number(match.Groups["day"]);
        var date = Day(match.Groups["year"], month, day, today);
        var weekday = match.Groups["weekday"];
        return weekday.Success && date?.DayOfWeek != DayOf(weekday.Value)
            ? null
            : date;
    }

    /// <summary>The day in the year given, or, with none, the next
    /// such day: this year's unless it has passed.</summary>
    private static DateOnly? Day(
        Group year,
        int month,
        int day,
        DateOnly today)
    {
        if (year.Success)
        {
            var given = Number(year);
            return Valid(given, month, day);
        }

        var thisYear = Valid(today.Year, month, day);
        if (thisYear is { } date && date >= today)
        {
            return date;
        }

        // 29 Feb, already past, waits for the next leap year.
        for (var later = today.Year + 1; later <= today.Year + 8; later++)
        {
            if (Valid(later, month, day) is { } next)
            {
                return next;
            }
        }

        return null;
    }

    private static DateOnly? Valid(
        int year,
        int month,
        int day)
    {
        return year is >= 1 and <= 9999
            && month is >= 1 and <= 12
            && day >= 1
            && day <= DateTime.DaysInMonth(year, month)
            ? new DateOnly(year, month, day)
            : null;
    }

    private static int Number(Group group)
    {
        return int.Parse(group.Value, CultureInfo.InvariantCulture);
    }

    private static DayOfWeek? DayOf(string word)
    {
        if (word.Length < 3)
        {
            return null;
        }

        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var name = day.ToString().ToLowerInvariant();
            if (name.StartsWith(word, StringComparison.Ordinal))
            {
                return day;
            }
        }

        return null;
    }

    /// <summary>The first <paramref name="day"/> after today, never
    /// today itself, as <see cref="QuickDates"/> counts.</summary>
    private static DateOnly Coming(
        DateOnly today,
        DayOfWeek day)
    {
        var days = ((int)day - (int)today.DayOfWeek + 7) % 7;
        return today.AddDays(days == 0 ? 7 : days);
    }

    private static DateOnly OnOrAfter(
        DateOnly today,
        DayOfWeek day)
    {
        return today.AddDays(((int)day - (int)today.DayOfWeek + 7) % 7);
    }
}
