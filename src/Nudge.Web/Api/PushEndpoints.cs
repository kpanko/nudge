using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Nudge.Web.Auth;
using Nudge.Web.Data;
using Nudge.Web.Push;

namespace Nudge.Web.Api;

/// <summary>
/// What the phone needs for pushes: GET /api/push/config, the
/// values to start Firebase with, and POST /api/push/devices, where
/// it leaves its push token.
/// </summary>
internal static class PushEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/push/config", Config)
            .WithName("PushConfig")
            .Produces<PhoneFirebaseConfig>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Takes()
            .WithSummary("Firebase settings for the phone")
            .WithDescription(
                "The values the phone starts Firebase Cloud Messaging"
                + " with: project, app id, API key and sender id. 404"
                + " if this server does not send pushes.");

        api.MapPost("/push/devices", RegisterAsync)
            .WithMetadata(new BookkeepingEndpoint())
            .WithName("RegisterPushDevice")
            .Accepts<PushRegistration>("application/json")
            .Produces<PushRegistered>()
            .ProducesValidationProblem()
            .WithSummary("Leave a phone's push token")
            .WithDescription(
                "The phone's Firebase Cloud Messaging token, kept under"
                + " the name of the API token the request is made with:"
                + " one push token per API token, the latest replacing"
                + " the one before; the same push token left under"
                + " another API token is forgotten there. The server"
                + " then sends it a data push, kind sync, after each"
                + " change, and kind remind when a reminder it has not"
                + " confirmed is 5 minutes overdue. Not a change:"
                + " nothing here is in the change log or can be"
                + " undone.");
    }

    private static IResult Config(
        HttpContext http,
        IServiceProvider services)
    {
        try
        {
            _ = new Query(http);
            return services.GetService<PushSettings>() is { } settings
                ? TypedResults.Ok(settings.Phone)
                : new ApiProblem(
                        StatusCodes.Status404NotFound,
                        "Push is off",
                        "This server does not send pushes.")
                    .ToResult(http);
        }
        catch (ApiProblem problem)
        {
            return problem.ToResult(http);
        }
    }

    private static async Task<IResult> RegisterAsync(
        HttpContext http,
        NudgeDbContext db,
        TimeProvider clock)
    {
        try
        {
            var aborted = http.RequestAborted;
            var device = ApiTokenAuthentication.TokenName(http.User)
                ?? throw new InvalidOperationException(
                    "An API request without a token name.");
            var token = await TokenAsync(http, aborted);
            db.Source = $"api:{device}";
            db.Description = "Register for pushes";
            var now = clock.GetUtcNow();
            // One transaction (SQLite's BEGIN IMMEDIATE, so one
            // writer at a time): the stale rows go only if the new
            // one is saved, and two registrations of the same push
            // token cannot both keep it.
            await using var transaction = await db.Database
                .BeginTransactionAsync(aborted);
            // One phone, one row: a push token left under another
            // API token is this phone's from an earlier sign-in, so
            // it would be pushed to twice.
            await db.PushDevices
                .Where(d => d.Token == token && d.Device != device)
                .ExecuteDeleteAsync(aborted);
            var known = await db.PushDevices.FindAsync([device], aborted);
            if (known is null)
            {
                db.PushDevices.Add(new PushDevice(device, token, now));
            }
            else
            {
                known.Replace(token, now);
            }

            try
            {
                await db.SaveChangesAsync(aborted);
            }
            catch (DbUpdateException) when (known is null)
            {
                // Registered at the same moment by another request:
                // the latest word wins.
                db.ChangeTracker.Clear();
                var other = await db.PushDevices.FindAsync([device], aborted);
                other!.Replace(token, now);
                await db.SaveChangesAsync(aborted);
            }

            await transaction.CommitAsync(aborted);
            return TypedResults.Ok(new PushRegistered(device));
        }
        catch (ApiProblem problem)
        {
            return problem.ToResult(http);
        }
    }

    private static async Task<string> TokenAsync(
        HttpContext http,
        CancellationToken aborted)
    {
        JsonNode? body;
        try
        {
            body = await JsonNode.ParseAsync(
                http.Request.Body,
                cancellationToken: aborted);
        }
        catch (JsonException)
        {
            throw ApiProblem.Invalid("body", "The body is not JSON.");
        }

        return body is JsonObject root
            && root["token"] is JsonValue value
            && value.TryGetValue<string>(out var token)
            && !string.IsNullOrWhiteSpace(token)
            && token.Length <= PushDevice.MaxTokenLength
                ? token
                : throw ApiProblem.Invalid(
                    "token",
                    "Send {\"token\": \"...\"}, the phone's push token.");
    }
}

/// <summary>The body of POST /api/push/devices.</summary>
/// <param name="Token">The phone's Firebase Cloud Messaging token.
/// </param>
public sealed record PushRegistration(string Token);

/// <summary>The answer of POST /api/push/devices.</summary>
/// <param name="Device">The name the push token is kept under: the
/// API token's.</param>
public sealed record PushRegistered(string Device);
