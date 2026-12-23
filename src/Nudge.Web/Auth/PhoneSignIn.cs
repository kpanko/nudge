using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Nudge.Web.Data;

namespace Nudge.Web.Auth;

/// <summary>
/// Signing in the Android app with the owner's Google account, so
/// that no token is copied by hand. The app opens
/// <see cref="StartPath"/> in the browser with a challenge: the
/// SHA-256 of a random verifier only the app knows (PKCE, RFC 7636).
/// The page needs the owner signed in, through the web UI's own
/// Google sign-in; it shows who is signing in and a button that hands
/// a one-time code to the app, by package name, not by a link any
/// app could claim. The app then sends the code and the verifier to
/// <see cref="TokenPath"/> and gets an API token of its own. A code
/// works once, for five minutes, and only with the verifier, so a
/// code seen or caught by anything else is worth nothing.
/// </summary>
public static partial class PhoneSignIn
{
    public const string StartPath = "/phone/signin";

    public const string TokenPath = "/phone/token";

    /// <summary>The app that is given the code.</summary>
    public const string AppPackage = "io.github.kpanko.nudge";

    /// <summary>How the app's address for a code begins.</summary>
    public const string AppScheme = "nudge";

    public const string AppHost = "signed-in";

    /// <summary>Tokens made here are named this, then the time.
    /// </summary>
    public const string TokenNamePrefix = "phone-";

    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);

    /// <summary>The longest part of a token's name taken from the
    /// phone's own name.</summary>
    public const int MaxLabelLength = 24;

    /// <param name="Code">The one-time code from the page.</param>
    /// <param name="Verifier">The app's secret whose SHA-256 was the
    /// challenge.</param>
    /// <param name="Device">What the phone calls itself, such as its
    /// model, so that the owner can tell phones apart. Optional.
    /// </param>
    /// <param name="Replaces">The token the app signed in with
    /// before, if it has one: it is signed out with this sign-in, so
    /// one phone signing in again keeps one token. Holding it is
    /// the proof that it is this phone's. Optional.</param>
    public sealed record TokenRequest(
        string? Code,
        string? Verifier,
        string? Device = null,
        string? Replaces = null);

    /// <param name="Token">The API token, shown this once.</param>
    /// <param name="Name">Its name, to revoke it by.</param>
    public sealed record TokenReply(string Token, string Name);

    public sealed record ErrorReply(string Error);

    public static IServiceCollection AddPhoneSignIn(
        this IServiceCollection services)
    {
        services.AddSingleton<PhoneSignInCodes>();
        return services;
    }

    public static void MapPhoneSignIn(this IEndpointRouteBuilder app)
    {
        app.MapGet(StartPath, Start)
            .RequireAuthorization(OwnerAuthentication.Policy)
            .ExcludeFromDescription();

        // Anonymous: the app has no cookie and no token yet. What
        // lets it in is a code from the owner's page and the
        // verifier behind that code's challenge.
        app.MapPost(TokenPath, TokenAsync)
            .AllowAnonymous()
            .ExcludeFromDescription();
    }

    /// <summary>The challenge, as the app sends it: 32 bytes of
    /// SHA-256 in base64url, without padding.</summary>
    public static bool IsChallenge(string? text)
    {
        return text is not null && Base64UrlPattern().IsMatch(text)
            && text.Length == 43;
    }

    /// <summary>The challenge for a verifier (S256).</summary>
    public static string ChallengeOf(string verifier)
    {
        return Base64Url.EncodeToString(
            SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    }

    /// <summary>The address that hands the code to the app, and to
    /// no other: an Android intent naming the package. The challenge
    /// goes with it, so the app can tell which of its sign-ins the
    /// code is for.</summary>
    public static string AppAddress(string code, string challenge)
    {
        return $"intent://{AppHost}?code={code}&challenge={challenge}"
            + $"#Intent;scheme={AppScheme};package={AppPackage};end";
    }

    private static IResult Start(
        HttpContext http,
        PhoneSignInCodes codes,
        string? challenge)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!IsChallenge(challenge))
        {
            return Page(
                "This sign-in link is not complete. Go back to the"
                    + " Nudge app and tap Sign in with Google again.",
                null,
                StatusCodes.Status400BadRequest);
        }

        var code = codes.Issue(challenge!);
        var email = http.User.FindFirstValue(OwnerAuthentication.EmailClaim);
        return Page(
            $"Sign in the Nudge app on this phone as {email}?",
            AppAddress(code, challenge!),
            StatusCodes.Status200OK);
    }

    private static async Task<IResult> TokenAsync(
        TokenRequest? request,
        PhoneSignInCodes codes,
        NudgeDbContext db,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        // The code is used up by any attempt, right or wrong, so it
        // cannot be tried against many verifiers.
        var challenge = request?.Code is { } code ? codes.Take(code) : null;
        if (challenge is null
            || request!.Verifier is not { } verifier
            || !VerifierPattern().IsMatch(verifier)
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(ChallengeOf(verifier)),
                Encoding.ASCII.GetBytes(challenge)))
        {
            return Results.Json(
                new ErrorReply(
                    "The sign-in did not check out or has expired."
                        + " Sign in again."),
                statusCode: StatusCodes.Status400BadRequest);
        }

        var now = clock.GetUtcNow();
        var name = TokenName(request.Device, now);
        // Each phone has its own sign-in; signing in on one leaves
        // the others signed in. Only the token this phone held
        // before, if it sent it, is signed out with the same save
        // that makes the new one.
        if (request.Replaces is { } replaces
            && await PhoneTokens.FindAsync(db, replaces, cancellationToken)
                is { } earlier)
        {
            await PhoneTokens.SignOutAsync(
                db,
                earlier,
                now,
                save: false,
                cancellationToken);
        }

        var (token, _) = await ApiTokens.CreateAsync(
            db,
            name,
            now,
            cancellationToken);
        return Results.Json(new TokenReply(token, name));
    }

    /// <summary>The name of a new phone token: the prefix, the
    /// phone's name if it sent one, the time, and a random end, so
    /// that two sign-ins in one second still get two names.</summary>
    public static string TokenName(string? device, DateTimeOffset now)
    {
        var label = Label(device);
        return TokenNamePrefix
            + (label.Length > 0 ? label + "-" : "")
            + now.UtcDateTime.ToString(
                "yyyyMMdd-HHmmss",
                System.Globalization.CultureInfo.InvariantCulture)
            + "-"
            + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3));
    }

    /// <summary>A phone's name as a token's name can hold it:
    /// letters and digits, runs of anything else made one '-', at
    /// most <see cref="MaxLabelLength"/> characters.</summary>
    public static string Label(string? device)
    {
        if (device is null)
        {
            return "";
        }

        var label = NotLabelPattern().Replace(device.Trim(), "-").Trim('-');
        return label.Length <= MaxLabelLength
            ? label
            : label[..MaxLabelLength].TrimEnd('-');
    }

    /// <summary>A plain page, with the button when there is a code.
    /// </summary>
    private static IResult Page(string text, string? address, int status)
    {
        var button = address is null
            ? ""
            : $"""<p><a class="button" href="{WebUtility.HtmlEncode(address)}">Sign in this phone</a></p>""";
        var html = $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="referrer" content="no-referrer">
            <title>Sign in the Nudge app</title>
            <style>
            body { font-family: system-ui, sans-serif; margin: 2rem 1.5rem;
                   line-height: 1.5; }
            .button { display: inline-block; padding: 0.8rem 1.4rem;
                      background: #1b5ab8; color: #fff; border-radius: 6px;
                      text-decoration: none; font-size: 1.1rem; }
            </style>
            </head>
            <body>
            <h1>Nudge</h1>
            <p>{{WebUtility.HtmlEncode(text)}}</p>
            {{button}}
            </body>
            </html>
            """;
        return Results.Content(html, "text/html; charset=utf-8", statusCode: status);
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\z")]
    private static partial Regex Base64UrlPattern();

    [GeneratedRegex(@"[^A-Za-z0-9]+")]
    private static partial Regex NotLabelPattern();

    // RFC 7636: 43 to 128 unreserved characters.
    [GeneratedRegex(@"^[A-Za-z0-9._~-]{43,128}\z")]
    private static partial Regex VerifierPattern();
}

/// <summary>
/// The one-time codes waiting for the app, kept in memory only: each
/// names the challenge it was issued for, and is taken once. A
/// restart drops them, which only means signing in again.
/// </summary>
public sealed class PhoneSignInCodes(TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, (string Challenge,
        DateTimeOffset Expires)> _codes = new(StringComparer.Ordinal);

    public string Issue(string challenge)
    {
        var now = clock.GetUtcNow();
        foreach (var old in _codes.Where(pair => pair.Value.Expires <= now))
        {
            _codes.TryRemove(old.Key, out _);
        }

        var code = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        _codes[code] = (challenge, now + PhoneSignIn.CodeLifetime);
        return code;
    }

    /// <summary>The challenge the code was issued for, or null if it
    /// is unknown, used or expired. Either way it is gone after.
    /// </summary>
    public string? Take(string code)
    {
        if (!_codes.TryRemove(code, out var entry))
        {
            return null;
        }

        return entry.Expires > clock.GetUtcNow() ? entry.Challenge : null;
    }
}
