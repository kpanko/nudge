using System.Globalization;
using System.Text.RegularExpressions;

namespace Nudge.Web.Components;

/// <summary>
/// The times a picker's typed box reads (see TimeField): 9, 9am,
/// 9 pm, 9:30, 9.30pm, 21:30, 21:30:15, noon, midnight, and no time
/// or none. Like Todoist, four digits with no colon (1300) are not
/// read.
/// </summary>
public static class TimeText
{
    /// <summary>What a refused time says.</summary>
    public const string Refusal =
        "Not a time Nudge reads. Try 9am, 14:30 or noon.";

    private static readonly Regex Clock = new(
        @"^(?<h>[0-9]{1,2})(?:[:.](?<m>[0-9]{2})(?::(?<s>[0-9]{2}))?)?"
            + @"\s*(?<half>a\.?m\.?|p\.?m\.?|a|p)?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Reads a typed time: true with the time, or with null
    /// for no time; false for words it does not read, or for an
    /// empty box.</summary>
    public static bool TryRead(
        string? text,
        out TimeOnly? time)
    {
        time = null;
        var words = (text ?? "").Trim().ToLowerInvariant();
        switch (words)
        {
            case "":
                return false;
            case "no time" or "none":
                return true;
            case "noon" or "midday":
                time = new TimeOnly(12, 0);
                return true;
            case "midnight":
                time = new TimeOnly(0, 0);
                return true;
        }

        var match = Clock.Match(words);
        if (!match.Success)
        {
            return false;
        }

        var hour = Number(match.Groups["h"]);
        var minute = match.Groups["m"].Success ? Number(match.Groups["m"]) : 0;
        var second = match.Groups["s"].Success ? Number(match.Groups["s"]) : 0;
        if (match.Groups["half"].Success)
        {
            if (hour is < 1 or > 12)
            {
                return false;
            }

            var afternoon = match.Groups["half"].Value.StartsWith('p');
            hour = hour % 12 + (afternoon ? 12 : 0);
        }

        if (hour > 23 || minute > 59 || second > 59)
        {
            return false;
        }

        time = new TimeOnly(hour, minute, second);
        return true;
    }

    private static int Number(Group group)
    {
        return int.Parse(group.Value, CultureInfo.InvariantCulture);
    }
}
