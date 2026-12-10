using System.Globalization;
using System.Text.RegularExpressions;
using Nudge.Core.Import;
using Nudge.Web.Api;
using Nudge.Web.Components;

namespace Nudge.Web.Mcp;

/// <summary>What a <c>due_string</c> asks for: a due date, or a
/// repeat and the due date and time it starts on.</summary>
public sealed record DueWanted(
    DueInput Due,
    RepeatInput? Repeat);

/// <summary>
/// Reads <c>add_task</c>'s <c>due_string</c>, which planning-agent
/// writes in Todoist's words: a date (<c>2026-12-10</c>, optionally
/// with <c>09:30</c>), a repeat Todoist would read (through the
/// import's translator, <see cref="TodoistRecurrence"/>), or the web
/// UI's date words (<see cref="CapturePhrase"/>: today, tomorrow, a
/// weekday, next friday). Anything else is refused, not guessed at.
/// </summary>
public static partial class DueString
{
    /// <summary>The text of a refusal: what is understood.</summary>
    public const string Understood =
        "Use YYYY-MM-DD with an optional HH:MM, today, tomorrow, a"
        + " weekday, \"next friday\", or a repeat such as \"every"
        + " monday\", \"every! 2 weeks\" or \"every 15th at 9am\".";

    /// <summary>The title the date words are read after: any word
    /// that is not one of theirs.</summary>
    private const string Placeholder = "x";

    /// <summary>Reads <paramref name="text"/>, or says why not.
    /// </summary>
    /// <param name="today">The owner's day, which "today" and the
    /// weekdays count from, and a repeat starts on.</param>
    public static (DueWanted? Due, string? Refusal) Read(
        string text,
        DateOnly today)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return (null, "due_string is empty. " + Understood);
        }

        if (DateAndTime().Match(trimmed) is { Success: true } match)
        {
            if (!DateOnly.TryParseExact(
                    match.Groups["date"].Value,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var date))
            {
                return (null, $"'{trimmed}' is not a real date.");
            }

            TimeOnly? time = null;
            if (match.Groups["time"].Success)
            {
                if (!TimeOnly.TryParseExact(
                        match.Groups["time"].Value,
                        "HH:mm",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var parsed))
                {
                    return (null, $"'{trimmed}' has no real time.");
                }

                time = parsed;
            }

            return (
                new DueWanted(
                    new DueInput { Date = date, Time = time },
                    null),
                null);
        }

        // Todoist's own repeat words first: planning-agent writes
        // them, and they cover more than the web UI's.
        var repeat = TodoistRecurrence.Translate(trimmed);
        if (repeat.Repeat is { } translated)
        {
            return (
                new DueWanted(
                    new DueInput
                    {
                        Date = translated.Start ?? today,
                        Time = translated.Time,
                    },
                    new RepeatInput
                    {
                        Rule = translated.Rule.ToString(),
                        Mode = translated.Mode,
                    }),
                null);
        }

        var captured = CapturePhrase.Read(
            Placeholder + " " + trimmed,
            today);
        if (captured.Title == Placeholder
            && (captured.Due is not null || captured.Repeat is not null))
        {
            return (
                new DueWanted(
                    captured.Due ?? new DueInput
                    {
                        Date = captured.Repeat!.Start ?? today,
                    },
                    captured.Repeat is { } words
                        ? new RepeatInput
                        {
                            Rule = words.Rule,
                            Mode = words.Mode,
                        }
                        : null),
                null);
        }

        return (
            null,
            $"due_string '{trimmed}' is not understood. {Understood}");
    }

    [GeneratedRegex(
        @"^(?<date>\d{4}-\d{2}-\d{2})(?:[ T](?<time>\d{2}:\d{2}))?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex DateAndTime();
}
