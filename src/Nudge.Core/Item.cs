namespace Nudge.Core;

/// <summary>
/// One thing to do. It may have a due date, and it may repeat; the
/// two are kept apart so that changing the due date of one occurrence
/// can never change or remove the repeat rule.
/// </summary>
public sealed class Item
{
    private readonly HashSet<Context> _contexts = [];
    private readonly List<Reminder> _reminders = [];

    // The completions made through this object, which is how they
    // reach the database: it is never loaded with the ones already
    // stored, so it is not the item's history. Read that from the
    // database's own list of completions.
    private readonly List<Completion> _completions = [];
    private string _title;
    private ItemState _state = ItemState.Inbox;
    private Priority _priority;
    private int? _duration;

    public Item(string title)
    {
        Id = Guid.CreateVersion7();
        _title = Name.Clean(title, nameof(title));
    }

    public Guid Id { get; }

    public string Title
    {
        get => _title;
        set => _title = Name.Clean(value, nameof(value));
    }

    public string Notes { get; set; } = "";

    /// <exception cref="ArgumentOutOfRangeException">The value is
    /// not one of the lists. A number can be cast to any enum, and
    /// an item in a list that does not exist would be shown nowhere.
    /// </exception>
    public ItemState State
    {
        get => _state;
        set => _state = Defined(value, nameof(value));
    }

    /// <exception cref="ArgumentOutOfRangeException">The value is
    /// not one of the priorities.</exception>
    public Priority Priority
    {
        get => _priority;
        set => _priority = Defined(value, nameof(value));
    }

    /// <summary>The project this item belongs to, if any.</summary>
    public Project? Project { get; set; }

    /// <summary>Hidden from action lists until this day.</summary>
    public DateOnly? DeferUntil { get; set; }

    /// <summary>Tells the planning agent to leave the due date alone.
    /// </summary>
    public bool DoNotAutoReschedule { get; set; }

    /// <summary>
    /// How long the item takes, in whole minutes, or null if not
    /// said. It is not tied to the due time: rescheduling the item or
    /// moving a repeating item to its next occurrence keeps it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is
    /// not between 1 and <see cref="MaxDurationMinutes"/>.</exception>
    public int? Duration
    {
        get => _duration;
        set
        {
            if (value is < 1 or > MaxDurationMinutes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    $"A duration is 1 to {MaxDurationMinutes} minutes.");
            }

            _duration = value;
        }
    }

    /// <summary>The longest duration: a week.</summary>
    public const int MaxDurationMinutes = 7 * 24 * 60;

    /// <summary>
    /// The day the item must be done by, or null. It is apart from
    /// the due date, the day it is planned for: rescheduling,
    /// completing an occurrence or finishing the item never changes
    /// it.
    /// </summary>
    public DateOnly? Deadline { get; set; }

    public IReadOnlyCollection<Context> Contexts => _contexts;

    public IReadOnlyList<Reminder> Reminders => _reminders;

    /// <summary>The day the current occurrence is due. Moving it
    /// reschedules this occurrence only.</summary>
    public DateOnly? DueDate { get; private set; }

    /// <summary>Time of day it is due; null means any time that day.
    /// A repeating item keeps it from one occurrence to the next.
    /// </summary>
    public TimeOnly? DueTime { get; private set; }

    /// <summary>How the item repeats, or null if it does not.</summary>
    public Recurrence? Recurrence { get; private set; }

    /// <summary>
    /// For a repeating item, the day the rule placed the current
    /// occurrence on. It equals <see cref="DueDate"/> until the
    /// occurrence is rescheduled, and it is what the next occurrence
    /// is worked out from. Null if the item does not repeat.
    /// </summary>
    public DateOnly? OccurrenceDate { get; private set; }

    /// <summary>When the item was finished for good. Completing one
    /// occurrence of a repeating item does not set this.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    public bool IsCompleted => CompletedAt is not null;

    /// <summary>When the item was deleted, or null if it has not
    /// been. A deleted item is kept, so that deleting it can be
    /// undone, but it is on no list and its reminders do not fire.
    /// </summary>
    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsDeleted => DeletedAt is not null;

    public void AddContext(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _contexts.Add(context);
    }

    public void RemoveContext(Context context)
    {
        _contexts.Remove(context);
    }

    public void AddReminder(Reminder reminder)
    {
        ArgumentNullException.ThrowIfNull(reminder);
        if (!_reminders.Contains(reminder))
        {
            _reminders.Add(reminder);
        }
    }

    public void RemoveReminder(Reminder reminder)
    {
        _reminders.Remove(reminder);
    }

    /// <summary>
    /// Sets or moves the due date. On a repeating item this
    /// reschedules the current occurrence only: the repeat rule, the
    /// rule's own day for this occurrence and the reminders are left
    /// exactly as they were.
    /// </summary>
    public void SetDue(
        DateOnly date,
        TimeOnly? time = null)
    {
        DueDate = date;
        DueTime = time;
    }

    /// <summary>Removes the due date and time.</summary>
    /// <exception cref="InvalidOperationException">The item repeats.
    /// A repeating item always has a due date; call
    /// <see cref="StopRepeating"/> first if that is what is wanted.
    /// </exception>
    public void ClearDue()
    {
        if (Recurrence is not null)
        {
            throw new InvalidOperationException(
                "A repeating item must have a due date.");
        }

        DueDate = null;
        DueTime = null;
    }

    /// <summary>
    /// Makes the item repeat, replacing any earlier rule. The due
    /// date becomes the first occurrence: for a fixed schedule, the
    /// first day on or after <paramref name="start"/> that the rule
    /// allows; for after-completion, <paramref name="start"/> itself.
    /// The due time is kept.
    /// </summary>
    /// <exception cref="ArgumentException">A fixed-schedule rule has
    /// no occurrence on or after <paramref name="start"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="mode"/> is not one of the modes.</exception>
    /// <exception cref="InvalidOperationException">The item is
    /// finished. It would keep <see cref="CompletedAt"/>, so it could
    /// not be completed and its reminders would not fire; undoing the
    /// completion is how it is reopened.</exception>
    public void Repeat(
        RecurrenceRule rule,
        RecurrenceMode mode,
        DateOnly start)
    {
        ArgumentNullException.ThrowIfNull(rule);
        Defined(mode, nameof(mode));
        if (IsCompleted)
        {
            throw new InvalidOperationException(
                "The item is completed; undo the completion before"
                + " making it repeat.");
        }

        var first = mode == RecurrenceMode.FixedSchedule
            ? rule.NextOnOrAfter(start, start)
            : start;
        if (first is not { } firstDay)
        {
            throw new ArgumentException(
                "The rule has no occurrence on or after the start day.",
                nameof(rule));
        }

        Recurrence = new Recurrence(rule, mode, start);
        OccurrenceDate = firstDay;
        DueDate = firstDay;
    }

    /// <summary>Removes the repeat rule. The due date stays.</summary>
    public void StopRepeating()
    {
        Recurrence = null;
        OccurrenceDate = null;
    }

    /// <summary>
    /// Completes the item. A repeating item moves on by exactly one
    /// occurrence and stays open; if the series has ended, or the
    /// item does not repeat, it is finished for good. Either way a
    /// <see cref="Completion"/> records what was done, and is saved
    /// with the item.
    /// </summary>
    /// <param name="at">When it was completed.</param>
    /// <param name="zone">The owner's time zone, which decides what
    /// day that was.</param>
    /// <returns>The record of this completion.</returns>
    /// <exception cref="InvalidOperationException">The item is
    /// already finished.</exception>
    public Completion Complete(
        DateTimeOffset at,
        TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (IsCompleted)
        {
            throw new InvalidOperationException(
                "The item is already completed.");
        }

        var completion = new Completion(
            Id,
            OccurrenceDate,
            DueDate,
            at);
        _completions.Add(completion);

        if (Recurrence is null || OccurrenceDate is not { } occurrence)
        {
            CompletedAt = at;
            return completion;
        }

        var completedOn = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(at, zone).DateTime);
        var next = Recurrence.NextAfterCompletion(occurrence, completedOn);
        if (next is not { } nextDay)
        {
            CompletedAt = at;
            return completion;
        }

        DeferUntil = NextDeferDate(occurrence, nextDay);
        OccurrenceDate = nextDay;
        DueDate = nextDay;
        return completion;
    }

    /// <summary>
    /// Skips the current occurrence of a repeating item: it moves on
    /// to the next occurrence exactly as <see cref="Complete"/> would,
    /// but nothing is recorded as done. The rule and the reminders
    /// stay as they are.
    /// </summary>
    /// <param name="at">When it was skipped.</param>
    /// <param name="zone">The owner's time zone, which decides what
    /// day that was.</param>
    /// <exception cref="InvalidOperationException">The item is
    /// finished, does not repeat, or its series has no later
    /// occurrence.</exception>
    public void Skip(
        DateTimeOffset at,
        TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (IsCompleted)
        {
            throw new InvalidOperationException(
                "The item is already completed.");
        }

        if (Recurrence is null || OccurrenceDate is not { } occurrence)
        {
            throw new InvalidOperationException(
                "The item does not repeat, so it has no next"
                + " occurrence to skip to.");
        }

        var today = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(at, zone).DateTime);
        var next = Recurrence.NextAfterCompletion(occurrence, today);
        if (next is not { } nextDay)
        {
            throw new InvalidOperationException(
                "The series has no later occurrence.");
        }

        DeferUntil = NextDeferDate(occurrence, nextDay);
        OccurrenceDate = nextDay;
        DueDate = nextDay;
    }

    /// <summary>
    /// Whether completing the item at <paramref name="at"/> would
    /// leave it exactly as it is: it repeats, the next occurrence
    /// comes out as the current one (an after-completion item done
    /// one interval early), and the due date and defer date would
    /// not move either. <see cref="Complete"/> would still record a
    /// completion.
    /// </summary>
    public bool CompletingWouldChangeNothing(
        DateTimeOffset at,
        TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (IsCompleted
            || Recurrence is null
            || OccurrenceDate is not { } occurrence)
        {
            return false;
        }

        var completedOn = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(at, zone).DateTime);
        return Recurrence.NextAfterCompletion(occurrence, completedOn)
                == occurrence
            && DueDate == occurrence
            && NextDeferDate(occurrence, occurrence) == DeferUntil;
    }

    /// <summary>
    /// Records a completion made before the item came to Nudge, such
    /// as one read from another app's history. Nothing about the
    /// item changes: it does not move on, and it is not finished.
    /// The record is saved with the item, like one made by
    /// <see cref="Complete"/>.
    /// </summary>
    /// <param name="at">When it was completed.</param>
    /// <param name="occurrenceDate">The day the rule placed that
    /// occurrence on, if it repeated and that is known.</param>
    /// <param name="dueDate">The day it was due, if known.</param>
    /// <returns>The record of this completion.</returns>
    public Completion RecordPastCompletion(
        DateTimeOffset at,
        DateOnly? occurrenceDate,
        DateOnly? dueDate)
    {
        var completion = new Completion(
            Id,
            occurrenceDate,
            dueDate,
            at);
        _completions.Add(completion);
        return completion;
    }

    /// <summary>
    /// Deletes the item by marking it. Nothing else about it
    /// changes, so taking the deletion back leaves it exactly as it
    /// was.
    /// </summary>
    /// <exception cref="InvalidOperationException">The item is
    /// already deleted.</exception>
    public void Delete(DateTimeOffset at)
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException(
                "The item is already deleted.");
        }

        DeletedAt = at;
    }

    /// <summary>The value, if the enum has a member for it.</summary>
    private static TEnum Defined<TEnum>(
        TEnum value,
        string paramName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                value,
                $"Not one of the {typeof(TEnum).Name} values.");
        }

        return value;
    }

    /// <summary>
    /// Where completing or skipping the current occurrence at
    /// <paramref name="at"/> would move this item, without moving
    /// it: the next occurrence, which is also the new due date, and
    /// the new defer date. Null if the item is finished, does not
    /// repeat, or its series has no later occurrence.
    /// </summary>
    /// <param name="at">When it would be completed.</param>
    /// <param name="zone">The owner's time zone, which decides what
    /// day that is.</param>
    public NextOccurrence? Next(
        DateTimeOffset at,
        TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (IsCompleted
            || Recurrence is null
            || OccurrenceDate is not { } occurrence)
        {
            return null;
        }

        var today = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(at, zone).DateTime);
        return Recurrence.NextAfterCompletion(occurrence, today) is { } next
            ? new NextOccurrence(next, NextDeferDate(occurrence, next))
            : null;
    }

    /// <summary>
    /// The defer date for the next occurrence: the same number of
    /// days ahead of it as the old one was ahead of the occurrence
    /// just completed. A defer date that was after that occurrence
    /// has done its job and is dropped.
    /// </summary>
    private DateOnly? NextDeferDate(
        DateOnly occurrence,
        DateOnly next)
    {
        if (DeferUntil is not { } defer || defer > occurrence)
        {
            return null;
        }

        // Kept as far ahead as before, unless that is before the
        // first day there is.
        var day = next.DayNumber - (occurrence.DayNumber - defer.DayNumber);
        return day < DateOnly.MinValue.DayNumber
            ? null
            : DateOnly.FromDayNumber(day);
    }
}

/// <summary>Where a repeating item moves when its current occurrence
/// is completed or skipped.</summary>
/// <param name="Date">The next occurrence, which is also its due
/// date; the due time stays.</param>
/// <param name="DeferUntil">The defer date that goes with it; null if
/// none.</param>
public sealed record NextOccurrence(
    DateOnly Date,
    DateOnly? DeferUntil);
