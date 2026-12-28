using Microsoft.EntityFrameworkCore;
using Nudge.Web.Data;

namespace Nudge.Web.Push;

/// <summary>
/// The two pushes the server sends. "sync" after anything changes,
/// so the phone catches up in seconds rather than at its next
/// hourly sync. "remind" when a reminder came due
/// <see cref="BackupAfter"/> ago and no phone has said anything
/// about it since: its alarm may not have been set or may not have
/// gone off, and the push wakes the phone, which syncs and shows
/// whatever is due. Each firing gets one backup push, recorded in
/// the delivery log as <see cref="DeliveryKind.Pushed"/>.
/// </summary>
public sealed class PushWork(
    NudgeDbContext db,
    IPushSender sender,
    OwnerTimeZone zone,
    TimeProvider clock,
    ILogger<PushWork> log)
{
    /// <summary>How long after a firing, with nothing from a phone,
    /// the backup push goes.</summary>
    public static readonly TimeSpan BackupAfter = TimeSpan.FromMinutes(5);

    /// <summary>A firing older than this gets no backup push: the
    /// phone no longer shows it either.</summary>
    public static readonly TimeSpan BackupWithin = TimeSpan.FromDays(1);

    /// <summary>The device name of what the server writes to the
    /// delivery log.</summary>
    public const string ServerDevice = "server";

    /// <summary>The number of the last change, or 0.</summary>
    public async Task<long> LastChangeAsync(
        CancellationToken cancellationToken)
    {
        return await db.Changes
            .MaxAsync(change => (long?)change.Id, cancellationToken) ?? 0;
    }

    /// <summary>
    /// Sends "sync" to every phone if a change was saved after
    /// <paramref name="seen"/>. Returns the last change now, to pass
    /// next time.
    /// </summary>
    public async Task<long> SyncIfChangedAsync(
        long seen,
        CancellationToken cancellationToken)
    {
        var last = await LastChangeAsync(cancellationToken);
        if (last > seen)
        {
            await SyncAsync(cancellationToken);
        }

        return last;
    }

    /// <summary>Sends "sync" to every phone.</summary>
    public async Task SyncAsync(CancellationToken cancellationToken)
    {
        await SendAllAsync(
            new Dictionary<string, string> { ["kind"] = "sync" },
            cancellationToken);
    }

    /// <summary>
    /// Sends "remind" to every phone for each firing that came due
    /// between <see cref="BackupWithin"/> and
    /// <see cref="BackupAfter"/> ago on an open item, that no phone
    /// has logged anything for but an alarm being set, and that has
    /// had no backup push yet. Returns how many firings that was.
    /// </summary>
    public async Task<int> BackupAsync(CancellationToken cancellationToken)
    {
        if (!await db.PushDevices.AnyAsync(cancellationToken))
        {
            return 0;
        }

        var now = clock.GetUtcNow();
        var due = (await db.Items.AsNoTracking().ToListAsync(cancellationToken))
            .Where(item => !item.IsCompleted)
            .SelectMany(
                item => item.Reminders.Select(
                    reminder => (item, reminder, at: FireTime(item, reminder))))
            .Where(
                r => r.at is { } at
                    && at <= now - BackupAfter
                    && at > now - BackupWithin)
            .ToList();
        if (due.Count == 0)
        {
            return 0;
        }

        var since = due.Min(r => r.at!.Value);
        var heard = (await db.Deliveries
                .AsNoTracking()
                .Where(delivery => delivery.FireAt >= since)
                .Where(delivery => delivery.Kind != DeliveryKind.Scheduled)
                .Select(delivery => new { delivery.ReminderId, delivery.FireAt })
                .ToListAsync(cancellationToken))
            .Select(d => new FiringKey(d.ReminderId, d.FireAt))
            .ToHashSet();
        var unheard = due
            .Where(r => !heard.Contains(new FiringKey(r.reminder.Id, r.at!.Value)))
            .ToList();
        if (unheard.Count == 0)
        {
            return 0;
        }

        // Recorded first: a push that fails is not tried again for
        // the same firing, which the Notifications page still lists.
        db.Source = $"push:{ServerDevice}";
        db.Description = "Backup push";
        foreach (var (item, reminder, at) in unheard)
        {
            db.Deliveries.Add(
                new Delivery(
                    Guid.NewGuid(),
                    item.Id,
                    reminder.Id,
                    at!.Value,
                    DeliveryKind.Pushed,
                    now,
                    until: null,
                    ServerDevice,
                    now));
        }

        await db.SaveChangesAsync(cancellationToken);
        log.LogInformation(
            "Push: backup push for {Count} unconfirmed reminders.",
            unheard.Count);
        await SendAllAsync(
            new Dictionary<string, string> { ["kind"] = "remind" },
            cancellationToken);
        return unheard.Count;
    }

    private async Task SendAllAsync(
        IReadOnlyDictionary<string, string> data,
        CancellationToken cancellationToken)
    {
        // Only phones still signed in: a row left by a token that
        // was revoked (a registration that raced its sign-out, or a
        // sign-in before sign-outs dropped rows) gets nothing.
        var devices = await db.PushDevices
            .AsNoTracking()
            .Where(
                device => db.ApiTokens.Any(
                    token => token.Name == device.Device
                        && token.RevokedAt == null))
            .ToListAsync(cancellationToken);
        var gone = new List<PushDevice>();
        foreach (var device in devices)
        {
            var outcome = await sender.SendAsync(
                device.Token,
                data,
                cancellationToken);
            if (outcome == PushOutcome.Gone)
            {
                gone.Add(device);
            }
        }

        if (gone.Count > 0)
        {
            log.LogInformation(
                "Push: forgetting {Count} phones Firebase no longer knows.",
                gone.Count);
            // Only while it still holds the token Firebase refused:
            // the phone may have left a new one meanwhile.
            foreach (var device in gone)
            {
                var (name, token) = (device.Device, device.Token);
                await db.PushDevices
                    .Where(d => d.Device == name && d.Token == token)
                    .ExecuteDeleteAsync(cancellationToken);
            }
        }
    }

    private DateTimeOffset? FireTime(
        Nudge.Core.Item item,
        Nudge.Core.Reminder reminder)
    {
        try
        {
            return reminder.FireTime(item, zone.Zone);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
