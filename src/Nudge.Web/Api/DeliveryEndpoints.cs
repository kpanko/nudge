using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Nudge.Web.Auth;
using Nudge.Web.Data;

namespace Nudge.Web.Api;

/// <summary>
/// Marks an API endpoint that keeps bookkeeping rather than the
/// owner's data, so it does not go through the write runner: what
/// it stores is not in the change log and cannot be undone.
/// </summary>
public sealed class BookkeepingEndpoint;

/// <summary>
/// POST /api/deliveries: the phone reports what happened to each
/// reminder it was given, for the delivery log. Entries are kept by
/// their id, so a batch sent twice is stored once.
/// </summary>
internal static class DeliveryEndpoints
{
    /// <summary>The most entries one request may carry.</summary>
    public const int MaxEntries = 500;

    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapPost("/deliveries", RecordAsync)
            .WithMetadata(new BookkeepingEndpoint())
            .WithName("RecordDeliveries")
            .Accepts<DeliveryUpload>("application/json")
            .Produces<DeliveriesRecorded>()
            .ProducesValidationProblem()
            .WithSummary("Record what a phone did with its reminders")
            .WithDescription(
                "For the delivery log: each entry says what happened on"
                + " the phone to one firing of a reminder (the reminder"
                + " at fireAt, as reminderTimes in GET /api/sync gave"
                + " it): scheduled, fired, shown, blocked (notifications"
                + " are off), completed, snoozed (until when) or swiped."
                + " The phone makes each entry's id; an entry already"
                + " stored is skipped, so a batch may be sent again."
                + " Not a change: nothing here is in the change log or"
                + $" can be undone. At most {MaxEntries} entries.");
    }

    private static async Task<IResult> RecordAsync(
        HttpContext http,
        NudgeDbContext db,
        TimeProvider clock,
        ChangeFeed feed)
    {
        try
        {
            var aborted = http.RequestAborted;
            var now = clock.GetUtcNow();
            var device = ApiTokenAuthentication.TokenName(http.User)
                ?? throw new InvalidOperationException(
                    "An API request without a token name.");
            var entries = Parse(
                await ReadAsync(http, aborted),
                device,
                now);
            db.Source = $"api:{device}";
            db.Description = "Record deliveries";

            // The same batch sent twice at once: the second save
            // meets the first's rows, and is tried again without
            // them.
            DeliveriesRecorded recorded;
            try
            {
                recorded = await StoreAsync(db, entries, now, aborted);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                recorded = await StoreAsync(db, entries, now, aborted);
            }

            if (recorded.Stored > 0)
            {
                // A reminder snoozed on the phone moves on
                // the Notifications page.
                feed.Raise();
            }

            return TypedResults.Ok(recorded);
        }
        catch (ApiProblem problem)
        {
            return problem.ToResult(http);
        }
    }

    /// <summary>Stores the entries not stored yet and not past
    /// keeping, and drops the stored ones past keeping.</summary>
    private static async Task<DeliveriesRecorded> StoreAsync(
        NudgeDbContext db,
        IReadOnlyList<Delivery> entries,
        DateTimeOffset now,
        CancellationToken aborted)
    {
        var cutoff = now - DeliveryLog.KeepFor;
        var ids = entries.Select(entry => entry.Id).ToList();
        var known = await db.Deliveries
            .Where(delivery => ids.Contains(delivery.Id))
            .Select(delivery => delivery.Id)
            .ToListAsync(aborted);
        var fresh = entries
            .Where(entry => !known.Contains(entry.Id))
            .Where(entry => entry.FireAt >= cutoff)
            .DistinctBy(entry => entry.Id)
            .ToList();
        db.Deliveries.AddRange(fresh);
        db.Deliveries.RemoveRange(
            await db.Deliveries
                .Where(delivery => delivery.FireAt < cutoff)
                .ToListAsync(aborted));
        await db.SaveChangesAsync(aborted);
        return new DeliveriesRecorded(entries.Count, fresh.Count);
    }

    private static async Task<JsonNode?> ReadAsync(
        HttpContext http,
        CancellationToken aborted)
    {
        try
        {
            return await JsonNode.ParseAsync(
                http.Request.Body,
                cancellationToken: aborted);
        }
        catch (JsonException)
        {
            throw ApiProblem.Invalid("body", "The body is not JSON.");
        }
    }

    private static List<Delivery> Parse(
        JsonNode? body,
        string device,
        DateTimeOffset now)
    {
        if (body is not JsonObject root
            || root["deliveries"] is not JsonArray list)
        {
            throw ApiProblem.Invalid(
                "deliveries",
                "Send {\"deliveries\": [...]}.");
        }

        if (list.Count > MaxEntries)
        {
            throw ApiProblem.Invalid(
                "deliveries",
                $"At most {MaxEntries} entries.");
        }

        var entries = new List<Delivery>(list.Count);
        for (var index = 0; index < list.Count; index++)
        {
            var field = $"deliveries[{index}]";
            if (list[index] is not JsonObject entry)
            {
                throw ApiProblem.Invalid(field, "An entry is an object.");
            }

            var kind = Kind(entry, field);
            var until = Instant(entry, "until", field, required: false);
            if (kind == DeliveryKind.Snoozed && until is null)
            {
                throw ApiProblem.Invalid(
                    $"{field}.until",
                    "A snooze says until when.");
            }

            entries.Add(
                new Delivery(
                    Id(entry, "id", field),
                    Id(entry, "itemId", field),
                    Id(entry, "reminderId", field),
                    Instant(entry, "fireAt", field, required: true)!.Value,
                    kind,
                    Instant(entry, "at", field, required: true)!.Value,
                    kind == DeliveryKind.Snoozed ? until : null,
                    device,
                    now));
        }

        return entries;
    }

    private static string? Text(JsonObject entry, string name)
    {
        return entry[name] is JsonValue value
            && value.TryGetValue<string>(out var text)
            ? text
            : null;
    }

    private static Guid Id(JsonObject entry, string name, string field)
    {
        return Guid.TryParse(Text(entry, name), out var id)
            ? id
            : throw ApiProblem.Invalid($"{field}.{name}", "Not an id.");
    }

    private static DateTimeOffset? Instant(
        JsonObject entry,
        string name,
        string field,
        bool required)
    {
        var text = Text(entry, name);
        if (text is null && !required && entry[name] is null)
        {
            return null;
        }

        return DateTimeOffset.TryParse(
                text,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out var at)
            && text!.Contains('T', StringComparison.Ordinal)
            ? at
            : throw ApiProblem.Invalid(
                $"{field}.{name}",
                "Not an instant, such as 2026-12-13T09:00:00Z.");
    }

    /// <summary>Each kind a phone may send, by its name in lower
    /// case, the only spelling taken. Pushed is the server's own, and
    /// Dismissed the web page's.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, DeliveryKind>
        Kinds = Enum.GetValues<DeliveryKind>()
            .Where(
                kind => kind is not (DeliveryKind.Pushed
                    or DeliveryKind.Dismissed))
            .ToDictionary(
                kind => kind.ToString().ToLowerInvariant(),
                kind => kind,
                StringComparer.Ordinal);

    private static DeliveryKind Kind(JsonObject entry, string field)
    {
        return Text(entry, "kind") is { } name
            && Kinds.TryGetValue(name, out var kind)
            ? kind
            : throw ApiProblem.Invalid(
                $"{field}.kind",
                "One of scheduled, fired, shown, blocked, completed,"
                + " snoozed or swiped.");
    }
}

/// <summary>The body of POST /api/deliveries.</summary>
public sealed record DeliveryUpload(IReadOnlyList<DeliveryEntry> Deliveries);

/// <summary>One entry of the delivery log, as the phone sends it.
/// </summary>
/// <param name="Id">Made by the phone, so a retry is stored once.
/// </param>
/// <param name="Kind">scheduled, fired, shown, blocked, completed,
/// snoozed or swiped.</param>
/// <param name="At">When it happened, by the phone's clock.</param>
/// <param name="Until">For snoozed: when it comes back.</param>
public sealed record DeliveryEntry(
    Guid Id,
    Guid ItemId,
    Guid ReminderId,
    DateTimeOffset FireAt,
    string Kind,
    DateTimeOffset At,
    DateTimeOffset? Until);

/// <summary>How many entries came, and how many were new.</summary>
public sealed record DeliveriesRecorded(
    int Received,
    int Stored);
