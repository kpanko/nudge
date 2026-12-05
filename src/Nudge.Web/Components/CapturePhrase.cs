using System.Text.RegularExpressions;
using Nudge.Core;
using Nudge.Web.Api;

namespace Nudge.Web.Components;

/// <summary>What a captured line asks for: its title, and the due
/// date or repeat its date words gave, if any.</summary>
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
/// The basic date words a capture understands, at the start of the
/// line with a title after them ("every friday eat a snack",
/// "tomorrow call the bank") or at its end with a title before them
/// ("eat a snack every friday", "call the bank on friday"). Words at
/// the start win: the end is then left in the title. Anything else
/// is a plain title. Repeats are on a fixed schedule. A weekday
/// means the next one, today included.
/// </summary>
/// <remarks>
/// <see cref="Words"/> and <see cref="EndWords"/> pick out the words,
/// both for the page to highlight as they are typed and for
/// <see cref="Read(string, DateOnly)"/>, so the two cannot disagree:
/// words are highlighted exactly when they will be read as a date.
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

    // The first character of a title: anything that neither .NET nor
    // JavaScript counts as white space. Listed out, as the two \s
    // differ (\u0085 is only .NET's, \uFEFF only JavaScript's), and a
    // title .NET would trim to nothing must not look like one.
    private const string TitleStart =
        @"[^\t\n\v\f\r \u0085\u00A0\u1680\u2000-\u200A"
        + @"\u2028\u2029\u202F\u205F\u3000\uFEFF]";

    /// <summary>What both sides trim off a capture: spaces and tabs
    /// only, as JavaScript's and .NET's trims differ.</summary>
    private static readonly char[] Blanks = [' ', '\t'];

    // Spaces and tabs, then the end: "no character at all", which both
    // engines read alike, unlike $.
    private const string End = "[ \\t]*(?![\\s\\S])";

    private const string Body =
        "(?:every" + Gap + "(?:day|weekday|month|year|"
        + Days
        + "|(?:week|2" + Gap + "weeks)(?:" + Gap + "on" + Gap + "(?:"
        + Days
        + "))?|(?:3|6)" + Gap + "months)|today|tomorrow|"
        + Days
        + ")";

    private const string Phrase = "^" + Body;

    /// <summary>The opening date words, followed by a title. Valid in
    /// both .NET and JavaScript, with no flags: it is matched, on both
    /// sides, against the text with leading spaces and tabs left out
    /// and only A to Z lowered (<see cref="AsciiLower"/>), so that no
    /// other letter folds to one of its letters (the Kelvin sign to
    /// k, as .NET's IgnoreCase would).</summary>
    public const string Words = Phrase + "(?=" + Gap + TitleStart + ")";

    /// <summary>Date words with only spaces after them, so far: not a
    /// date yet, since a capture with no title is read as a plain
    /// title. The page marks them as pending, apart from
    /// <see cref="Words"/>, so that a backspace can dismiss them
    /// before the title is typed. The end is written as "no character
    /// at all", which both engines read alike, unlike $.</summary>
    public const string PendingWords =
        Phrase + "(?=" + Gap + "(?![\\s\\S]))";

    /// <summary>Date words at the end, in the group <c>words</c>: after
    /// a title, a gap, and followed by nothing but spaces and tabs.
    /// At the end, a weekday may also be "on friday". Matched as
    /// <see cref="Words"/> is, and only when it finds nothing. The
    /// match ends with the words, and starts with the last word of
    /// the title, which has a character of a title in it
    /// (<see cref="TitleStart"/>), and is not one that would make the
    /// words part of a longer phrase: "every", or "on", "week on" or
    /// "weeks on" before a weekday. So "every friday" alone, or "every week
    /// on friday", is never read as "friday" with a title of the rest.
    /// The first match is the longest: "pay rent every 2 weeks on
    /// friday" reads all five words.</summary>
    public const string EndWords =
        "(?:^|[ \\t])"
        + "(?!every" + Gap
        + "|(?:weeks?" + Gap + ")?on" + Gap + "(?:" + Days + "))"
        + "(?=[^ \\t]*" + TitleStart + ")[^ \\t]+"
        + Gap
        + "(?<words>" + Body + "|on" + Gap + "(?:" + Days + "))"
        + "(?=" + End + ")";

    private const string Weekdays = "MO,TU,WE,TH,FR";

    private const RegexOptions Options = RegexOptions.CultureInvariant;

    private static readonly Regex Opening = new(Words, Options);

    private static readonly Regex Closing = new(EndWords, Options);

    private static readonly Regex OnDay = new("^on" + Gap, Options);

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
            Trim(form["title"].ToString()),
            today,
            form[PlainField].ToString());
    }

    /// <summary>A capture as both sides read it: spaces and tabs
    /// trimmed, and nothing else.</summary>
    public static string Trim(string text)
    {
        return text.Trim(Blanks);
    }

    /// <summary>A to Z lowered, every other character as it is, so
    /// that the length and places stay the same.</summary>
    public static string AsciiLower(string text)
    {
        return string.Create(
            text.Length,
            text,
            (span, source) =>
            {
                for (var i = 0; i < source.Length; i++)
                {
                    var c = source[i];
                    span[i] = c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
                }
            });
    }

    /// <summary>Whether <paramref name="dismissed"/>, the date words
    /// the owner said are not a date, are still at the start or the
    /// end of the text as whole words: at the start, followed by the
    /// end, a space or a tab; at the end, after a space or a tab, and
    /// followed by nothing but spaces and tabs. Once they are not, the
    /// dismissal is over; "every week" dismissed does not cover
    /// "every weekday", nor "day" cover "call mom today".</summary>
    public static bool StillDismissed(
        string text,
        string? dismissed)
    {
        if (dismissed is null)
        {
            return false;
        }

        var words = AsciiLower(Trim(dismissed));
        var start = AsciiLower(text.TrimStart(Blanks));
        if (words.Length == 0)
        {
            return false;
        }

        if (start.StartsWith(words, StringComparison.Ordinal)
            && (start.Length == words.Length
                || start[words.Length] is ' ' or '\t'))
        {
            return true;
        }

        var all = start.TrimEnd(Blanks);
        return all.Length > words.Length
            && all.EndsWith(words, StringComparison.Ordinal)
            && all[all.Length - words.Length - 1] is ' ' or '\t';
    }

    /// <summary>Reads a trimmed captured line, as a plain title if its
    /// date words were dismissed.</summary>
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
        var lowered = AsciiLower(text);
        var opening = Opening.Match(lowered);
        if (opening.Success)
        {
            return Parse(
                opening.Value,
                Trim(text[opening.Length..]),
                today);
        }

        var closing = Closing.Match(lowered).Groups["words"];
        return closing.Success
            ? Parse(closing.Value, Trim(text[..closing.Index]), today)
            : CapturedText.Plain(text);
    }

    /// <summary>The date words, as matched (A to Z lowered), and the
    /// title that is left.</summary>
    private static CapturedText Parse(
        string phrase,
        string title,
        DateOnly today)
    {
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
            new DueInput { Date = DayOf(OnDay.Replace(phrase, ""), today) },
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
                "WEEKDAY" => (
                    $"FREQ=DAILY;BYDAY={Weekdays}",
                    FirstWeekday(today)),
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

    // A weekday series captured at the weekend starts on Monday, so
    // its first due date is one the rule allows.
    private static DateOnly FirstWeekday(DateOnly today)
    {
        return today.DayOfWeek switch
        {
            DayOfWeek.Saturday => today.AddDays(2),
            DayOfWeek.Sunday => today.AddDays(1),
            _ => today,
        };
    }

    private static DateOnly NextOnOrAfter(
        DateOnly today,
        DayOfWeek day)
    {
        return today.AddDays(((int)day - (int)today.DayOfWeek + 7) % 7);
    }
}
