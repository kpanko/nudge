using System.Globalization;
using System.Text.RegularExpressions;
using Nudge.Core;

namespace Nudge.Web.Components;

/// <summary>How the web UI writes values, and reads them back from
/// its forms.</summary>
public static partial class Words
{
    public static string List(ItemState state)
    {
        return state switch
        {
            ItemState.Inbox => "Inbox",
            ItemState.NextAction => "Next action",
            ItemState.WaitingFor => "Waiting for",
            ItemState.Someday => "Someday/maybe",
            _ => state.ToString(),
        };
    }

    public static string Priority(Priority priority)
    {
        return priority == Nudge.Core.Priority.None
            ? "No priority"
            : $"{priority} priority";
    }

    /// <summary>The data-priority of an element, which gives the rings
    /// in it the priority's colour (see app.css); null, so no
    /// attribute, for none.</summary>
    public static string? PriorityMark(Priority priority)
    {
        return priority switch
        {
            Nudge.Core.Priority.High => "high",
            Nudge.Core.Priority.Medium => "medium",
            Nudge.Core.Priority.Low => "low",
            _ => null,
        };
    }

    public static string Mode(RecurrenceMode mode)
    {
        return mode switch
        {
            RecurrenceMode.FixedSchedule => "on a fixed schedule",
            RecurrenceMode.AfterCompletion => "after completion",
            _ => mode.ToString(),
        };
    }

    /// <summary>yyyy-MM-dd, as a date input takes it; empty for
    /// none.</summary>
    public static string Date(DateOnly? date)
    {
        return date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ?? "";
    }

    /// <summary>HH:mm, as a time input takes it; empty for none.
    /// </summary>
    public static string Time(TimeOnly? time)
    {
        return time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
    }

    /// <summary>A time as a form sends it back: HH:mm, or HH:mm:ss
    /// when it has seconds, so that saving the form keeps them.
    /// </summary>
    public static string TimeValue(TimeOnly? time)
    {
        return time is { } t && (t.Second != 0 || t.Millisecond != 0)
            ? t.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : Time(time);
    }

    /// <summary>An instant in the owner's time zone.</summary>
    public static string Instant(
        DateTimeOffset instant,
        TimeZoneInfo zone)
    {
        return TimeZoneInfo.ConvertTime(instant, zone)
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>A date from a form; empty is none.</summary>
    public static bool TryDate(
        string? text,
        out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (DateOnly.TryParseExact(
                text.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            date = parsed;
            return true;
        }

        return false;
    }

    /// <summary>A time from a form, HH:mm or HH:mm:ss; empty is none.
    /// </summary>
    public static bool TryTime(
        string? text,
        out TimeOnly? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (TimeOnly.TryParseExact(
                text.Trim(),
                ["HH:mm", "HH:mm:ss"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            time = parsed;
            return true;
        }

        return false;
    }

    /// <summary>A duration in minutes as Todoist shows it: 30m, 1h,
    /// 1h 30m; empty for none.</summary>
    public static string Duration(int? minutes)
    {
        if (minutes is not { } total)
        {
            return "";
        }

        var hours = total / 60;
        var rest = total % 60;
        return (hours, rest) switch
        {
            (0, _) => $"{rest}m",
            (_, 0) => $"{hours}h",
            _ => $"{hours}h {rest}m",
        };
    }

    /// <summary>
    /// A duration from a form: whole minutes ("45"), or hours and
    /// minutes ("1h 30m", "1h30m", "2h", "90m", "1.5h"); empty is
    /// none. It must come to 1 minute to a week.
    /// </summary>
    public static bool TryDuration(
        string? text,
        out int? minutes)
    {
        minutes = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var match = DurationPattern().Match(text.Trim());
        if (!match.Success
            || !(match.Groups["plain"].Success
                || match.Groups["hours"].Success
                || match.Groups["minutes"].Success))
        {
            return false;
        }

        decimal total;
        if (match.Groups["plain"].Success)
        {
            total = decimal.Parse(
                match.Groups["plain"].Value,
                CultureInfo.InvariantCulture);
        }
        else
        {
            total = 0;
            if (match.Groups["hours"].Success)
            {
                total += 60 * decimal.Parse(
                    match.Groups["hours"].Value,
                    CultureInfo.InvariantCulture);
            }

            if (match.Groups["minutes"].Success)
            {
                total += decimal.Parse(
                    match.Groups["minutes"].Value,
                    CultureInfo.InvariantCulture);
            }
        }

        if (total != Math.Floor(total)
            || total < 1
            || total > Item.MaxDurationMinutes)
        {
            return false;
        }

        minutes = (int)total;
        return true;
    }

    // "45", or "1h 30m", "1.5 hours", "90 min" and the like. ASCII
    // digits only: \d would match digits double.Parse refuses.
    private const string DurationText =
        @"^(?:(?<plain>[0-9]{1,5})"
        + @"|(?:(?<hours>[0-9]{1,3}(?:\.[0-9]+)?)\s*h(?:ours?|rs?)?)?"
        + @"\s*(?:(?<minutes>[0-9]{1,5})\s*m(?:in(?:ute)?s?)?)?)$";

    [GeneratedRegex(DurationText, RegexOptions.IgnoreCase)]
    private static partial Regex DurationPattern();

    /// <summary>A GUID from a form; empty is none.</summary>
    public static bool TryGuid(
        string? text,
        out Guid? id)
    {
        id = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (Guid.TryParse(text.Trim(), out var parsed))
        {
            id = parsed;
            return true;
        }

        return false;
    }

    /// <summary>A value of an enum from a form, by its name.
    /// </summary>
    public static bool TryEnum<T>(
        string? text,
        out T value)
        where T : struct, Enum
    {
        return Enum.TryParse(text?.Trim(), ignoreCase: false, out value)
            && Enum.IsDefined(value);
    }
}
