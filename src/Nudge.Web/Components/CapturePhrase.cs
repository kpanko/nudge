using System.Text.RegularExpressions;
using Nudge.Core;
using Nudge.Web.Api;

namespace Nudge.Web.Components;

/// <summary>What a captured line asks for: its title, the due date
/// or repeat its date words gave, if any, and what its tokens
/// (<see cref="CaptureTokens"/>) gave.</summary>
public sealed record CapturedText(
    string Title,
    DueInput? Due,
    RepeatInput? Repeat)
{
    /// <summary>The project #name named, or null.</summary>
    public CaptureName? Project { get; init; }

    /// <summary>The contexts @name named, each once.</summary>
    public IReadOnlyList<CaptureName> Contexts { get; init; } = [];

    /// <summary>The priority p1 to p4 gave, or null.</summary>
    public Priority? Priority { get; init; }

    /// <summary>The deadline {day} gave, or null.</summary>
    public DateOnly? Deadline { get; init; }

    /// <summary>Whether any token was read.</summary>
    public bool HasTokens =>
        Project is not null
        || Contexts.Count > 0
        || Priority is not null
        || Deadline is not null;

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
/// ("eat a snack every friday", "call the bank on friday", "call
/// mom next friday"). Only one phrase is read: with words at both
/// ends, the end is, and the start is left in the title, as Todoist
/// reads it. Anything else is a plain title. Repeats are on a fixed
/// schedule. A weekday means the next one, today included; "next
/// friday" means the one a week after that, counted from tomorrow.
/// </summary>
/// <remarks>
/// <see cref="Words"/> and <see cref="EndWords"/> pick out the words,
/// both for the page to highlight as they are typed and for
/// <see cref="Read(string, DateOnly)"/>, so the two cannot disagree:
/// words are highlighted exactly when they will be read as a date.
/// </remarks>
public static class CapturePhrase
{
    /// <summary>The hidden field of a posted capture: the date words
    /// the owner said are not a date, after <see cref="EndMark"/> if
    /// they are at the end, or empty.</summary>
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

    /// <summary>Words that, just before date words at the end, may
    /// make them part of a longer date phrase.</summary>
    private const string Connectors =
        "after|before|other|and|or|every|next|this|last|until|by|from"
        + "|to|of|weeks?|days?|months?|years?";

    /// <summary>Words that, just before a weekday at the end, make it
    /// part of a holiday's name.</summary>
    private const string Holidays =
        "black|cyber|good|giving|super|palm|ash|easter|holy";

    /// <summary>The mark before the words of a dismissal at the end;
    /// a dismissal at the start is the words alone. Kept in the
    /// script, CaptureBox.razor.js, as well.</summary>
    public const string EndMark = "end:";

    /// <summary>Date words at the end, in the group <c>words</c>: after
    /// a title, a gap, and followed by nothing but spaces and tabs.
    /// At the end, a weekday may also be "on friday", "next friday"
    /// or "on next friday". Matched as <see cref="Words"/> is, and
    /// tried first: when it finds words, words at the start stay in
    /// the title. The match ends with the words, and starts with the
    /// last word of the title, which has a character of a title in
    /// it (<see cref="TitleStart"/>). That word is not one that could
    /// make the words the tail of a longer date phrase
    /// (<see cref="Connectors"/>, or "on" before a weekday), so
    /// "every other friday" or "the day after tomorrow" stays a
    /// title, and "every friday" alone is not "friday" titled
    /// "every". A number may be that word, decimal or not: "pay 3.5
    /// friday" is "pay 3.5", due Friday, as Todoist reads it. Nor is
    /// a lone weekday read after a word that makes it a holiday
    /// (<see cref="Holidays"/>): "shop black friday". The first match
    /// is the longest: "pay rent every 2 weeks on friday" reads all
    /// five words.</summary>
    public const string EndWords =
        "(?:^|[ \\t])"
        + "(?!(?:" + Connectors + "|on(?=" + Gap
        + "(?:next" + Gap + ")?(?:" + Days + ")))" + Gap
        + "|(?:" + Holidays + ")" + Gap + "(?:" + Days + ")"
        + "(?=" + End + "))"
        + "(?=[^ \\t]*" + TitleStart + ")[^ \\t]+"
        + Gap
        + "(?<words>" + Body
        + "|(?:on" + Gap + ")?(?:next" + Gap + ")?(?:" + Days + "))"
        + "(?=" + End + ")";

    private const string Weekdays = "MO,TU,WE,TH,FR";

    private const RegexOptions Options = RegexOptions.CultureInvariant;

    private static readonly Regex Opening = new(Words, Options);

    private static readonly Regex Closing = new(EndWords, Options);

    private static readonly Regex OnDay = new("^on" + Gap, Options);

    private static readonly Regex NextDay = new(
        "^next" + Gap + "(?<day>" + Days + ")$",
        Options);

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
        DateOnly today,
        CaptureNames names)
    {
        return Read(
            Trim(form["title"].ToString()),
            today,
            form[PlainField].ToString(),
            names);
    }

    /// <summary>The text the date words are read from: the capture
    /// with its tokens cut out.</summary>
    public static string Rest(
        string text,
        CaptureNames names)
    {
        // Whether a word is a token does not hang on the day.
        return CaptureTokens.Find(Trim(text), names, Anyday).Rest;
    }

    private static readonly DateOnly Anyday = new(2000, 1, 3);

    /// <summary>The day that day words name: today, tomorrow, a
    /// weekday, "on" a weekday or "next" and a weekday; lowered from
    /// A to Z.</summary>
    public static DateOnly Day(
        string words,
        DateOnly today)
    {
        return DayOf(OnDay.Replace(words, ""), today);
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
    /// the owner said are not a date, are still at their end of the
    /// text as whole words: words at the start (as they are), followed
    /// by the end, a space or a tab; words at the end (after
    /// <see cref="EndMark"/>), after a space or a tab, and followed by
    /// nothing but spaces and tabs. Once they are not, the dismissal
    /// is over; "every week" dismissed does not cover "every weekday",
    /// nor "day" cover "call mom today".</summary>
    public static bool StillDismissed(
        string text,
        string? dismissed)
    {
        return Dismissal(text, dismissed) is not null;
    }

    /// <summary>As <see cref="StillDismissed(string, string?)"/>, in
    /// the text left once the tokens are cut out.</summary>
    public static bool StillDismissed(
        string text,
        string? dismissed,
        CaptureNames names)
    {
        return StillDismissed(Rest(text, names), dismissed);
    }

    /// <summary>The end whose words are still dismissed: false for
    /// the start, true for the end, or null if none is.</summary>
    private static bool? Dismissal(
        string text,
        string? dismissed)
    {
        if (dismissed is null)
        {
            return null;
        }

        var atEnd = dismissed.StartsWith(EndMark, StringComparison.Ordinal);
        var words = AsciiLower(
            Trim(atEnd ? dismissed[EndMark.Length..] : dismissed));
        var start = AsciiLower(text.TrimStart(Blanks));
        if (words.Length == 0)
        {
            return null;
        }

        if (!atEnd
            && start.StartsWith(words, StringComparison.Ordinal)
            && (start.Length == words.Length
                || start[words.Length] is ' ' or '\t'))
        {
            return false;
        }

        var all = start.TrimEnd(Blanks);
        var still = atEnd
            && all.Length > words.Length
            && all.EndsWith(words, StringComparison.Ordinal)
            && all[all.Length - words.Length - 1] is ' ' or '\t';
        return still ? true : null;
    }

    /// <summary>Reads a trimmed captured line, as a plain title if
    /// the date words it would be read with were dismissed.</summary>
    public static CapturedText Read(
        string text,
        DateOnly today,
        string? dismissed)
    {
        return ReadOne(text, today, Dismissal(text, dismissed));
    }

    /// <summary>Reads a trimmed captured line with its tokens: the
    /// date words and title from what is left once they are cut out.
    /// </summary>
    public static CapturedText Read(
        string text,
        DateOnly today,
        string? dismissed,
        CaptureNames names)
    {
        var cut = CaptureTokens.Find(text, names, today);
        var read = ReadOne(
            cut.Rest,
            today,
            Dismissal(cut.Rest, dismissed));
        if (cut.Tokens.Count == 0)
        {
            return read;
        }

        CaptureName? project = null;
        Priority? priority = null;
        DateOnly? deadline = null;
        var contexts = new List<CaptureName>();
        foreach (var token in cut.Tokens)
        {
            switch (token.Kind)
            {
                case CaptureTokenKind.Project:
                    project = token.Name;
                    break;
                case CaptureTokenKind.Context:
                    if (!contexts.Any(c => c.Id == token.Name!.Id))
                    {
                        contexts.Add(token.Name!);
                    }

                    break;
                case CaptureTokenKind.Priority:
                    priority = token.Priority;
                    break;
                case CaptureTokenKind.Deadline:
                    deadline = token.Deadline;
                    break;
            }
        }

        return read with
        {
            Project = project,
            Contexts = contexts,
            Priority = priority,
            Deadline = deadline,
        };
    }

    /// <summary>Reads a trimmed captured line.</summary>
    public static CapturedText Read(
        string text,
        DateOnly today)
    {
        return ReadOne(text, today, null);
    }

    /// <summary>The words at the end if there are any, else those at
    /// the start; none if the end that would be read is
    /// <paramref name="dismissedAtEnd"/> (false for the start, true
    /// for the end).</summary>
    private static CapturedText ReadOne(
        string text,
        DateOnly today,
        bool? dismissedAtEnd)
    {
        var lowered = AsciiLower(text);
        var closing = Closing.Match(lowered).Groups["words"];
        if (closing.Success)
        {
            return dismissedAtEnd == true
                ? CapturedText.Plain(text)
                : Parse(closing.Value, Trim(text[..closing.Index]), today);
        }

        var opening = Opening.Match(lowered);
        return opening.Success && dismissedAtEnd != false
            ? Parse(opening.Value, Trim(text[opening.Length..]), today)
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

        var next = NextDay.Match(word);
        if (next.Success)
        {
            return NextWeeks(
                today,
                Enum.Parse<DayOfWeek>(next.Groups["day"].Value, true));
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

    // "next friday", as Todoist reads it: the Friday after the next
    // one, counting from tomorrow. On a Saturday that is 13 days on,
    // on a Thursday 8 days on, and on a Friday 14.
    private static DateOnly NextWeeks(
        DateOnly today,
        DayOfWeek day)
    {
        return NextOnOrAfter(today.AddDays(1), day).AddDays(7);
    }

    private static DateOnly NextOnOrAfter(
        DateOnly today,
        DayOfWeek day)
    {
        return today.AddDays(((int)day - (int)today.DayOfWeek + 7) % 7);
    }
}
