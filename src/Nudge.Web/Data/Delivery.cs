namespace Nudge.Web.Data;

/// <summary>What happened to one firing of a reminder on a phone,
/// or how it was answered on the web.</summary>
public enum DeliveryKind
{
    /// <summary>The phone set an alarm for it.</summary>
    Scheduled,

    /// <summary>The alarm went off.</summary>
    Fired,

    /// <summary>The notification went up.</summary>
    Shown,

    /// <summary>The notification could not go up: notifications
    /// are turned off for the app.</summary>
    Blocked,

    /// <summary>Completed from the notification.</summary>
    Completed,

    /// <summary>Snoozed from the notification, until
    /// <see cref="Delivery.Until"/>.</summary>
    Snoozed,

    /// <summary>Swiped away, which is not an answer: it shows
    /// again.</summary>
    Swiped,

    /// <summary>Written by the server, never sent by a phone: no
    /// phone had confirmed it a while after it was due, so the
    /// server sent a backup push to wake the phone.</summary>
    Pushed,

    /// <summary>Moved to another day, or on to the next occurrence,
    /// from the notification. The item's new due date reaches the
    /// server as an ordinary write.</summary>
    Rescheduled,

    /// <summary>Dismissed from the web page's alert, never sent by a
    /// phone: no phone rings for it any more, but it stays on the
    /// Notifications page, under Missed.</summary>
    Dismissed,
}

/// <summary>
/// One entry of the delivery log: something that happened on a
/// phone to one firing of a reminder, which is the reminder at one
/// instant (<see cref="ReminderId"/> and <see cref="FireAt"/>). The
/// phone makes the id, so an entry sent twice is kept once.
/// </summary>
/// <remarks>
/// Bookkeeping about the phone, not the owner's data: like
/// <see cref="ApiToken"/>, entries are not recorded in the change
/// log, so they never show as changes and an undo leaves them be.
/// They are kept for <see cref="DeliveryLog.KeepFor"/>.
/// </remarks>
public sealed class Delivery
{
    public Delivery(
        Guid id,
        Guid itemId,
        Guid reminderId,
        DateTimeOffset fireAt,
        DeliveryKind kind,
        DateTimeOffset at,
        DateTimeOffset? until,
        string device,
        DateTimeOffset receivedAt)
    {
        Id = id;
        ItemId = itemId;
        ReminderId = reminderId;
        FireAt = fireAt;
        Kind = kind;
        At = at;
        Until = until;
        Device = device;
        ReceivedAt = receivedAt;
    }

    public Guid Id { get; private set; }

    public Guid ItemId { get; private set; }

    public Guid ReminderId { get; private set; }

    /// <summary>When the reminder was due to fire, as the server
    /// gave it to the phone.</summary>
    public DateTimeOffset FireAt { get; private set; }

    public DeliveryKind Kind { get; private set; }

    /// <summary>When it happened, by the phone's clock.</summary>
    public DateTimeOffset At { get; private set; }

    /// <summary>For <see cref="DeliveryKind.Snoozed"/>, when the
    /// reminder comes back.</summary>
    public DateTimeOffset? Until { get; private set; }

    /// <summary>The name of the API token the phone sent it with.
    /// </summary>
    public string Device { get; private set; }

    /// <summary>When the server got it.</summary>
    public DateTimeOffset ReceivedAt { get; private set; }
}
