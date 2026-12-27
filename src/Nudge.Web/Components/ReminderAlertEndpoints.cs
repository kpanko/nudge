using System.Globalization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Nudge.Web.Auth;
using Nudge.Web.Data;
using Nudge.Web.Push;

namespace Nudge.Web.Components;

/// <summary>
/// What the reminder alerts (<c>wwwroot/reminders.js</c>) ask the
/// server: which reminders have come due, to complete an item from
/// its alert, and to keep a Snooze or Dismiss. All need the owner
/// signed in, as every page does; the writes also need the
/// antiforgery token the layout puts on the page. Completing has a
/// key, so that it is carried out once however often it is sent.
/// Snooze and Dismiss go in the delivery log, where the phone's own
/// answers are, and a push has the phones sync and quiet theirs.
/// </summary>
public static class ReminderAlertEndpoints
{
    public const string DuePath = "/reminders/due";

    public const string CompletePath = "/reminders/complete";

    public const string AnswerPath = "/reminders/answer";

    /// <summary>One reminder that has come due, as the page shows it.
    /// </summary>
    /// <param name="Key">Names this firing: the reminder and the
    /// instant it fired. The same reminder firing again, for the next
    /// occurrence or a new due date, has a new key, so a dismissal in
    /// the browser does not hide it.</param>
    /// <param name="When">When it fired, in words, in the owner's
    /// time zone.</param>
    /// <param name="Occurrence">The occurrence it is for, for a
    /// repeating item (empty otherwise), sent back to complete it, so
    /// that an alert left open cannot complete the next one.</param>
    /// <param name="Since">When it was last to show: its fire time, or
    /// the end of a later snooze, wherever that was picked.</param>
    public sealed record DueReminder(
        string Key,
        Guid ItemId,
        string Title,
        string Url,
        DateTimeOffset FiredAt,
        string When,
        string Occurrence,
        Guid ReminderId,
        DateTimeOffset Since);

    /// <param name="Next">When the next reminder comes due, if one
    /// does.</param>
    public sealed record DueReminders(
        IReadOnlyList<DueReminder> Due,
        DateTimeOffset? Next);

    /// <summary>What completing from an alert came to: the change to
    /// offer to undo, or why it was refused.</summary>
    public sealed record CompleteReply(
        long? ChangeId,
        string? Error);

    public static void MapReminderAlerts(this IEndpointRouteBuilder app)
    {
        app.MapGet(DuePath, DueAsync)
            .RequireAuthorization(OwnerAuthentication.Policy)
            .ExcludeFromDescription();
        // The form is read here, not bound: a bound form with a bad
        // token is an exception, which the exception handler answers
        // with a 500. The antiforgery middleware checks the token
        // and says so; the endpoint answers a bad one with a 400.
        app.MapPost(CompletePath, CompleteAsync)
            .RequireAuthorization(OwnerAuthentication.Policy)
            .WithMetadata(new RequireAntiforgeryTokenAttribute())
            .ExcludeFromDescription();
        app.MapPost(AnswerPath, AnswerAsync)
            .RequireAuthorization(OwnerAuthentication.Policy)
            .WithMetadata(new RequireAntiforgeryTokenAttribute())
            .ExcludeFromDescription();
    }

    private static async Task<IResult> DueAsync(
        UiQueries queries,
        HttpContext http)
    {
        var alerts = await queries.AlertsAsync(http.RequestAborted);
        var today = queries.Today();
        var due = alerts.Due
            .Select(
                missed => new DueReminder(
                    $"{missed.Reminder.Id:N}-"
                        + missed.FiredAt.ToUnixTimeSeconds(),
                    missed.Item.Id,
                    missed.Item.Title,
                    $"/items/{missed.Item.Id}",
                    missed.FiredAt,
                    Plain.Instant(missed.FiredAt, queries.Zone, today),
                    missed.Item.Recurrence is null
                        ? ""
                        : Words.Date(missed.Item.OccurrenceDate),
                    missed.Reminder.Id,
                    missed.Phone?.SnoozedUntil is { } until
                        && until > missed.FiredAt
                            ? until
                            : missed.FiredAt))
            .ToList();
        // Never kept: the list changes as the clock moves.
        http.Response.Headers.CacheControl = "no-store";
        return Results.Json(new DueReminders(due, alerts.Next));
    }

    /// <summary>
    /// Completes the item an alert is about, as its round button in a
    /// list would: the same write, recorded as made from the web UI,
    /// with Undo. The form's fields are <c>key</c>, <c>item</c> and
    /// <c>occurrence</c>, with the antiforgery token; without a valid
    /// one it is refused with a 400.
    /// </summary>
    private static async Task<IResult> CompleteAsync(
        HttpContext http,
        WebWrites writes)
    {
        if (!IsFromPage(http))
        {
            return OutOfDate();
        }

        var form = await http.Request.ReadFormAsync(http.RequestAborted);
        if (!Guid.TryParse(form["item"], out var id))
        {
            return Refused("The item is not known.");
        }

        if (!Words.TryDate(form["occurrence"], out var occurrence))
        {
            return Refused("The occurrence is not a date.");
        }

        var result = await writes.CompleteAsync(
            form["key"].ToString(),
            id,
            occurrence);
        http.Response.Headers.CacheControl = "no-store";
        return result.Error is { } error
            ? Refused(error)
            : Results.Json(new CompleteReply(result.ChangeId, null));
    }

    /// <summary>
    /// Keeps a Snooze or Dismiss made on an alert, or takes it back.
    /// The form's fields are <c>id</c>, made by the page, so that one
    /// sent twice is kept once; <c>item</c>, <c>reminder</c> and
    /// <c>firedAt</c>, the firing; <c>until</c> for a snooze; and
    /// <c>ago</c>, how many milliseconds before sending it was made,
    /// so that one held up is not taken for later than an answer the
    /// phone gave meanwhile. To take it back: <c>undo</c>, the id.
    /// With the antiforgery token.
    /// </summary>
    private static async Task<IResult> AnswerAsync(
        HttpContext http,
        NudgeDbContext db,
        UiQueries queries,
        PushSignal push,
        Nudge.Web.Api.ChangeFeed feed)
    {
        if (!IsFromPage(http))
        {
            return OutOfDate();
        }

        var aborted = http.RequestAborted;
        var form = await http.Request.ReadFormAsync(aborted);
        http.Response.Headers.CacheControl = "no-store";
        if (Guid.TryParse(form["undo"], out var undo))
        {
            await db.Deliveries
                .Where(
                    delivery => delivery.Id == undo
                        && delivery.Device == DeliveryLog.WebDevice)
                .ExecuteDeleteAsync(aborted);
            push.Ask();
            feed.Raise();
            return Results.Json(new CompleteReply(null, null));
        }

        if (!Guid.TryParse(form["id"], out var id)
            || !Guid.TryParse(form["item"], out var itemId)
            || !Guid.TryParse(form["reminder"], out var reminderId)
            || !TryInstant(form["firedAt"], out var firedAt))
        {
            return Refused("The reminder is not known.");
        }

        DateTimeOffset? until = null;
        if (form["until"].ToString() is { Length: > 0 } text)
        {
            if (!TryInstant(text, out var end))
            {
                return Refused("The end of the snooze is not a time.");
            }

            until = end;
        }

        if (!await queries.FiresAtAsync(itemId, reminderId, firedAt, aborted))
        {
            return Refused("The item was completed or changed meanwhile.");
        }

        if (!await db.Deliveries.AnyAsync(d => d.Id == id, aborted))
        {
            var now = queries.Now();
            var ago = int.TryParse(
                form["ago"],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var ms)
                    ? TimeSpan.FromMilliseconds(Math.Min(ms, MaxAgoMs))
                    : TimeSpan.Zero;
            db.Source = DeliveryLog.WebDevice;
            db.Description = "Answer a reminder";
            db.Deliveries.Add(
                new Delivery(
                    id,
                    itemId,
                    reminderId,
                    firedAt,
                    until is null
                        ? DeliveryKind.Dismissed
                        : DeliveryKind.Snoozed,
                    now - ago,
                    until,
                    DeliveryLog.WebDevice,
                    now));
            await db.SaveChangesAsync(aborted);
            push.Ask();
            feed.Raise();
        }

        return Results.Json(new CompleteReply(null, null));
    }

    /// <summary>The page gives up on a send well before this.</summary>
    private const int MaxAgoMs = 5 * 60 * 1000;

    private static bool TryInstant(string? text, out DateTimeOffset at)
    {
        return DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out at);
    }

    private static bool IsFromPage(HttpContext http)
    {
        return http.Features.Get<IAntiforgeryValidationFeature>()
                is { IsValid: true }
            && http.Request.HasFormContentType;
    }

    private static IResult OutOfDate()
    {
        // With a body: one without would be answered again by the
        // web UI's not-found page, which reads the form.
        return Results.Json(
            new CompleteReply(
                null,
                "The page is out of date. Reload it and try again."),
            statusCode: StatusCodes.Status400BadRequest);
    }

    private static IResult Refused(string error)
    {
        return Results.Json(
            new CompleteReply(null, error),
            statusCode: StatusCodes.Status409Conflict);
    }
}
