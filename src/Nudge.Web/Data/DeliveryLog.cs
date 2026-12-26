using Microsoft.EntityFrameworkCore;

namespace Nudge.Web.Data;

/// <summary>One firing of a reminder: the reminder at one instant.
/// </summary>
public readonly record struct FiringKey(
    Guid ReminderId,
    DateTimeOffset FireAt);

/// <summary>
/// What the delivery log says about one firing: when the phone
/// showed it, and the last answer to it, there or on the web, if
/// any.
/// </summary>
public sealed record FiringOnPhone(
    DateTimeOffset? ShownAt,
    DeliveryKind? Answer,
    DateTimeOffset? AnsweredAt,
    DateTimeOffset? SnoozedUntil)
{
    /// <summary>Whether the reminder is snoozed and has not come
    /// back yet.</summary>
    public bool SnoozedPast(DateTimeOffset now)
    {
        return Answer == DeliveryKind.Snoozed && SnoozedUntil > now;
    }
}

/// <summary>
/// The last answer to one firing of a reminder, wherever it was
/// given, where that is a snooze or a dismissal: what a phone needs
/// to quiet its own notification. Completing and rescheduling reach
/// it as the item's.
/// </summary>
/// <param name="Id">The entry's id. An answer taken back is no
/// longer given.</param>
/// <param name="Kind">snoozed or dismissed.</param>
/// <param name="At">When it was given.</param>
/// <param name="Until">For snoozed: when it comes back.</param>
public sealed record ReminderAnswer(
    Guid Id,
    Guid ReminderId,
    DateTimeOffset FireAt,
    string Kind,
    DateTimeOffset At,
    DateTimeOffset? Until);

/// <summary>Reads and keeps the delivery log.</summary>
public static class DeliveryLog
{
    /// <summary>How long entries are kept, counted from the firing.
    /// </summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

    /// <summary>The device name of what the web page's alerts write.
    /// </summary>
    public const string WebDevice = "web";

    /// <summary>How long after a firing came due, or its snooze
    /// ended, its answer is still given: a phone shows it for a day.
    /// </summary>
    private static readonly TimeSpan AnswersFor = TimeSpan.FromDays(2);

    /// <summary>The snoozes and dismissals that are the last answer
    /// to a firing still of interest at <paramref name="now"/>.
    /// </summary>
    public static async Task<IReadOnlyList<ReminderAnswer>> AnswersAsync(
        NudgeDbContext db,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var since = now - KeepFor;
        var entries = await db.Deliveries
            .AsNoTracking()
            .Where(delivery => delivery.FireAt >= since)
            .Where(
                delivery => delivery.Kind == DeliveryKind.Completed
                    || delivery.Kind == DeliveryKind.Snoozed
                    || delivery.Kind == DeliveryKind.Rescheduled
                    || delivery.Kind == DeliveryKind.Swiped
                    || delivery.Kind == DeliveryKind.Dismissed)
            .ToListAsync(cancellationToken);
        return entries
            .GroupBy(delivery => new FiringKey(
                delivery.ReminderId,
                delivery.FireAt))
            .Select(group => group.OrderBy(delivery => delivery.At).Last())
            .Where(
                last => last.Kind is DeliveryKind.Snoozed
                    or DeliveryKind.Dismissed)
            .Where(last => (last.Until ?? last.FireAt) > now - AnswersFor)
            .OrderBy(last => last.At)
            .Select(
                last => new ReminderAnswer(
                    last.Id,
                    last.ReminderId,
                    last.FireAt,
                    last.Kind == DeliveryKind.Snoozed
                        ? "snoozed"
                        : "dismissed",
                    last.At,
                    last.Until))
            .ToList();
    }

    /// <summary>
    /// What the log says about each firing at or after
    /// <paramref name="since"/>. A firing the log has nothing on is
    /// not in the answer.
    /// </summary>
    public static async Task<IReadOnlyDictionary<FiringKey, FiringOnPhone>>
        FiringsAsync(
            NudgeDbContext db,
            DateTimeOffset since,
            CancellationToken cancellationToken = default)
    {
        var entries = await db.Deliveries
            .AsNoTracking()
            .Where(delivery => delivery.FireAt >= since)
            .ToListAsync(cancellationToken);
        return entries
            .GroupBy(delivery => new FiringKey(
                delivery.ReminderId,
                delivery.FireAt))
            .ToDictionary(group => group.Key, group => Summary(group));
    }

    private static FiringOnPhone Summary(IEnumerable<Delivery> entries)
    {
        var ordered = entries.OrderBy(delivery => delivery.At).ToList();
        var shown = ordered
            .FirstOrDefault(delivery => delivery.Kind == DeliveryKind.Shown);

        // A swipe after a snooze is the latest word: the reminder is
        // unanswered again.
        var answer = ordered.LastOrDefault(
            delivery => delivery.Kind is DeliveryKind.Completed
                or DeliveryKind.Snoozed
                or DeliveryKind.Rescheduled
                or DeliveryKind.Swiped
                or DeliveryKind.Dismissed);
        return new FiringOnPhone(
            shown?.At,
            answer?.Kind,
            answer?.At,
            answer?.Until);
    }
}
