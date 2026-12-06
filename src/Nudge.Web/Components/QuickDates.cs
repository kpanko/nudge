namespace Nudge.Web.Components;

/// <summary>One of a row's quick date choices, and the day it sets.
/// </summary>
public sealed record QuickDate(
    string Name,
    DateOnly Date);

/// <summary>
/// The quick date choices on a list's rows: Today, Tomorrow, This
/// weekend and Next week, counted from the owner's today. They are
/// sent as a reschedule, the item page's due date write, so on a
/// repeating item they move only the current occurrence; its rule and
/// reminders stay.
/// </summary>
public static class QuickDates
{
    /// <summary>The owner's today at <paramref name="now"/>, as
    /// <see cref="UiQueries.Today"/> has it.</summary>
    public static DateOnly Today(
        DateTimeOffset now,
        TimeZoneInfo zone)
    {
        return DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(now, zone).DateTime);
    }

    /// <summary>
    /// The choices, in the order shown. This weekend is the coming
    /// Saturday (on a Saturday or a Sunday, the next one); Next week
    /// is the coming Monday (on a Sunday, that is tomorrow).
    /// </summary>
    public static IReadOnlyList<QuickDate> For(DateOnly today)
    {
        return
        [
            new QuickDate("Today", today),
            new QuickDate("Tomorrow", today.AddDays(1)),
            new QuickDate("This weekend", Coming(today, DayOfWeek.Saturday)),
            new QuickDate("Next week", Coming(today, DayOfWeek.Monday)),
        ];
    }

    /// <summary>The first <paramref name="day"/> after today, never
    /// today itself.</summary>
    private static DateOnly Coming(
        DateOnly today,
        DayOfWeek day)
    {
        var days = ((int)day - (int)today.DayOfWeek + 7) % 7;
        return today.AddDays(days == 0 ? 7 : days);
    }

    /// <summary>Sends a choice: the due date moved to
    /// <paramref name="date"/>, keeping its time, or cleared when it
    /// is null. These are the item page's writes, so each is one
    /// change from the web UI, kept against its key and undoable.
    /// </summary>
    public static Task<WebWriteResult> SetAsync(
        WebWrites writes,
        string key,
        Guid id,
        DateOnly? date)
    {
        return date is { } day
            ? writes.UpdateDueAsync(key, id, day, time: null)
            : writes.ClearDueAsync(key, id);
    }
}
