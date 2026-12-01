using System.Text.RegularExpressions;
using Nudge.Core;
using Nudge.Web.Api;

namespace Nudge.Web.Components;

/// <summary>What a captured line asks for: its title, and the due
/// date or repeat its opening words gave, if any.</summary>
public sealed record CapturedText(
    string Title,
    DueInput? Due,
    RepeatInput? Repeat)
{
    /// <summary>A line with no date words: the title alone.</summary>
    public static CapturedText Plain(string title)
    {
        return new CapturedText(title, null, null);
    }
}

/// <summary>
/// The basic date words a capture understands, only at the start of
/// the line and only with a title after them: "every friday eat a
/// snack", "tomorrow call the bank". Anything else is a plain title.
/// Repeats are on a fixed schedule. A weekday means the next one,
/// today included.
/// </summary>
/// <remarks>
/// <see cref="Words"/> picks out the opening words, both for the page
/// to highlight as they are typed and for <see cref="Read(string,
/// DateOnly)"/>, so the two cannot disagree: words are highlighted
/// exactly when they will be read as a date.
/// </remarks>
public static class CapturePhrase
{
    /// <summary>The hidden field of a posted capture: the opening
    /// words the owner said are not a date, or empty.</summary>
    public const string PlainField = "plainTitle";

    private const string Days =
        "sunday|monday|tuesday|wednesday|thursday|friday|saturday";

    // Spaces and tabs only, rather than \s, which .NET and JavaScript
    // read a little differently.
    private const string Gap = "[ \\t]+";

    private const string Phrase =
        "^(?:every" + Gap + "(?:day|weekday|month|year|"
        + Days
        + "|(?:week|2" + Gap + "weeks)(?:" + Gap + "on" + Gap + "(?:"
        + Days
        + "))?|(?:3|6)" + Gap + "months)|today|tomorrow|"
        + Days
        + ")";

    /// <summary>The opening date words, followed by a title. Valid in
    /// both .NET and JavaScript; the page reads it with the "i" flag
    /// after leaving out leading spaces.</summary>
    public const string Words = Phrase + "(?=" + Gap + "\\S)";

    /// <summary>Date words with only spaces after them, so far: not a
    /// date yet, since a capture with no title is read as a plain
    /// title. The page marks them as pending, apart from
    /// <see cref="Words"/>, so that a backspace can dismiss them
    /// before the title is typed.</summary>
    public const string PendingWords = Phrase + "(?=" + Gap + "$)";

    private const string Weekdays = "MO,TU,WE,TH,FR";

    private const RegexOptions Options =
        RegexOptions.IgnoreCase
        | RegexOptions.CultureInvariant;

    private static readonly Regex Opening = new(Words, Options);

    private static readonly Regex Repeating = new(
        "^every" + Gap + "(?:"
        + "(?<unit>day|weekday|month|year)"
        + $"|(?<day>{Days})"
        + $"|(?<weeks>week|2{Gap}weeks)(?:{Gap}on{Gap}(?<day>{Days}))?"
        + $"|(?<months>3|6){Gap}months"
        + ")$",
        Options);

    /// <summary>Reads a posted capture form, keeping the line as a
    /// plain title if the owner dismissed its date words.</summary>
    public static CapturedText FromForm(
        IFormCollection form,
        DateOnly today)
    {
        return Read(
            form["title"].ToString().Trim(),
            today,
            form[PlainField].ToString());
    }

    /// <summary>Whether <paramref name="dismissed"/>, the opening words
    /// the owner said are not a date, still opens the text. Once the
    /// text no longer starts with them, the dismissal is over.
    /// </summary>
    public static bool StillDismissed(
        string text,
        string? dismissed)
    {
        return !string.IsNullOrWhiteSpace(dismissed)
            && text.TrimStart().StartsWith(
                dismissed.Trim(),
                StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads a trimmed captured line, as a plain title if its
    /// opening words were dismissed.</summary>
    public static CapturedText Read(
        string text,
        DateOnly today,
        string? dismissed)
    {
        return StillDismissed(text, dismissed)
            ? CapturedText.Plain(text)
            : Read(text, today);
    }

    /// <summary>Reads a trimmed captured line.</summary>
    public static CapturedText Read(
        string text,
        DateOnly today)
    {
        var opening = Opening.Match(text);
        if (!opening.Success)
        {
            return CapturedText.Plain(text);
        }

        var phrase = opening.Value;
        var title = text[phrase.Length..].Trim();
        var repeating = Repeating.Match(phrase);
        if (repeating.Success)
        {
            var (rule, start) = RuleOf(repeating, today);
            return new CapturedText(
                title,
                null,
                new RepeatInput
                {
                    Rule = rule,
                    Mode = RecurrenceMode.FixedSchedule,
                    Start = start,
                });
        }

        return new CapturedText(
            title,
            new DueInput { Date = DayOf(phrase, today) },
            null);
    }

    private static (string Rule, DateOnly Start) RuleOf(
        Match match,
        DateOnly today)
    {
        if (match.Groups["months"].Success)
        {
            var months = match.Groups["months"].Value;
            return ($"FREQ=MONTHLY;INTERVAL={months}", today);
        }

        if (match.Groups["unit"].Success)
        {
            var unit = match.Groups["unit"].Value.ToUpperInvariant();
            return unit switch
            {
                "DAY" => ("FREQ=DAILY", today),
                "WEEKDAY" => ($"FREQ=DAILY;BYDAY={Weekdays}", today),
                "MONTH" => ("FREQ=MONTHLY", today),
                _ => ("FREQ=YEARLY", today),
            };
        }

        var day = match.Groups["day"].Success
            ? Enum.Parse<DayOfWeek>(match.Groups["day"].Value, true)
            : today.DayOfWeek;
        var everyTwo = match.Groups["weeks"].Value.StartsWith('2');
        var code = day.ToString()[..2].ToUpperInvariant();

        // The series starts on the day itself, so that an every-two-
        // weeks rule counts its weeks from the first occurrence.
        return (
            everyTwo
                ? $"FREQ=WEEKLY;INTERVAL=2;BYDAY={code}"
                : $"FREQ=WEEKLY;BYDAY={code}",
            NextOnOrAfter(today, day));
    }

    private static DateOnly DayOf(
        string word,
        DateOnly today)
    {
        if (word.Equals("today", StringComparison.OrdinalIgnoreCase))
        {
            return today;
        }

        return word.Equals("tomorrow", StringComparison.OrdinalIgnoreCase)
            ? today.AddDays(1)
            : NextOnOrAfter(today, Enum.Parse<DayOfWeek>(word, true));
    }

    private static DateOnly NextOnOrAfter(
        DateOnly today,
        DayOfWeek day)
    {
        return today.AddDays(((int)day - (int)today.DayOfWeek + 7) % 7);
    }
}
