using Microsoft.EntityFrameworkCore;

namespace Nudge.Web.Data;

/// <summary>One firing of a reminder: the reminder at one instant.
/// </summary>
public readonly record struct FiringKey(
    Guid ReminderId,
    DateTimeOffset FireAt);

/// <summary>
/// What the delivery log says about one firing: when the phone
/// showed it, and the last answer it gave, if any.
/// </summary>
public sealed record FiringOnPhone(
    DateTimeOffset? ShownAt,
    DeliveryKind? Answer,
    DateTimeOffset? AnsweredAt,
    DateTimeOffset? SnoozedUntil)
{
    /// <summary>Whether the reminder is snoozed on the phone and
    /// has not come back yet.</summary>
    public bool SnoozedPast(DateTimeOffset now)
    {
        return Answer == DeliveryKind.Snoozed && SnoozedUntil > now;
    }
}

/// <summary>Reads and keeps the delivery log.</summary>
public static class DeliveryLog
{
    /// <summary>How long entries are kept, counted from the firing.
    /// </summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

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
                or DeliveryKind.Swiped);
        return new FiringOnPhone(
            shown?.At,
            answer?.Kind,
            answer?.At,
            answer?.Until);
    }
}
