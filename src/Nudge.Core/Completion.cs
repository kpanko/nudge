namespace Nudge.Core;

/// <summary>
/// A record that an item was completed once: which occurrence, when
/// it was due, and when it was done. A repeating item rolls forward
/// to its next occurrence, so this is what is left of the ones that
/// were done. It is made by <see cref="Item.Complete"/> and never
/// changed afterwards.
/// </summary>
public sealed class Completion
{
    internal Completion(
        Guid itemId,
        DateOnly? occurrenceDate,
        DateOnly? dueDate,
        DateTimeOffset completedAt)
    {
        Id = Guid.CreateVersion7();
        ItemId = itemId;
        OccurrenceDate = occurrenceDate;
        DueDate = dueDate;
        CompletedAt = completedAt;
    }

    public Guid Id { get; }

    /// <summary>The item that was completed.</summary>
    public Guid ItemId { get; }

    /// <summary>For a repeating item, the day the rule placed the
    /// occurrence that was completed on; null if the item did not
    /// repeat.</summary>
    public DateOnly? OccurrenceDate { get; }

    /// <summary>The day it was due when it was completed, which may
    /// differ from <see cref="OccurrenceDate"/> if that occurrence
    /// was rescheduled; null if it had no due date.</summary>
    public DateOnly? DueDate { get; }

    /// <summary>When it was completed.</summary>
    public DateTimeOffset CompletedAt { get; }
}
