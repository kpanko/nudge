using Microsoft.AspNetCore.Antiforgery;
using Nudge.Web.Auth;

namespace Nudge.Web.Components;

/// <summary>
/// What the reminder alerts (<c>wwwroot/reminders.js</c>) ask the
/// server: which reminders have come due, and to complete an item
/// from its alert. Both need the owner signed in, as every page does;
/// completing also needs the antiforgery token the layout puts on the
/// page, and a key, so that it is carried out once however often it
/// is sent. Dismiss and Snooze are the browser's own and write
/// nothing: until the phone records acknowledgements (M5) there is
/// nowhere on the server to keep them.
/// </summary>
public static class ReminderAlertEndpoints
{
    public const string DuePath = "/reminders/due";

    public const string CompletePath = "/reminders/complete";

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
    public sealed record DueReminder(
        string Key,
        Guid ItemId,
        string Title,
        string Url,
        DateTimeOffset FiredAt,
        string When,
        string Occurrence);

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
                        : Words.Date(missed.Item.OccurrenceDate)))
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
        if (http.Features.Get<IAntiforgeryValidationFeature>()
                is not { IsValid: true }
            || !http.Request.HasFormContentType)
        {
            // With a body: one without would be answered again by the
            // web UI's not-found page, which reads the form.
            return Results.Json(
                new CompleteReply(
                    null,
                    "The page is out of date. Reload it and try again."),
                statusCode: StatusCodes.Status400BadRequest);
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

    private static IResult Refused(string error)
    {
        return Results.Json(
            new CompleteReply(null, error),
            statusCode: StatusCodes.Status409Conflict);
    }
}
