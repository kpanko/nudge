using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Nudge.Web.Push;

/// <summary>What became of one push.</summary>
public enum PushOutcome
{
    Sent,

    /// <summary>Firebase no longer knows the phone's token: the app
    /// was removed, or the token replaced. Forget it.</summary>
    Gone,

    /// <summary>Not sent this time; the next push may be.</summary>
    Failed,
}

/// <summary>Sends one data push to one phone.</summary>
public interface IPushSender
{
    /// <param name="token">The phone's push token.</param>
    /// <param name="data">The message's data; the app reads
    /// "kind".</param>
    Task<PushOutcome> SendAsync(
        string token,
        IReadOnlyDictionary<string, string> data,
        CancellationToken cancellationToken);
}

/// <summary>
/// Sends pushes through the FCM HTTP v1 API. Each request carries
/// an access token got from Google's OAuth server with a JWT signed
/// by the service account's key, kept until shortly before it runs
/// out.
/// </summary>
public sealed class FcmSender(
    HttpClient http,
    PushSettings settings,
    TimeProvider clock,
    ILogger<FcmSender> log) : IPushSender
{
    private const string Scope =
        "https://www.googleapis.com/auth/firebase.messaging";

    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _accessTokenUntil;

    public async Task<PushOutcome> SendAsync(
        string token,
        IReadOnlyDictionary<string, string> data,
        CancellationToken cancellationToken)
    {
        string access;
        try
        {
            access = await AccessTokenAsync(cancellationToken);
        }
        catch (Exception e) when (Unreached(e, cancellationToken))
        {
            log.LogWarning(
                "Push: no access token from Google ({Error}).",
                e.Message);
            return PushOutcome.Failed;
        }

        var account = settings.Account;
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "https://fcm.googleapis.com/v1/projects/"
                + $"{Uri.EscapeDataString(account.ProjectId)}/messages:send");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", access);
        request.Content = new StringContent(
            Message(token, data).ToJsonString(),
            Encoding.UTF8,
            "application/json");
        try
        {
            using var response = await http.SendAsync(
                request,
                cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return PushOutcome.Sent;
            }

            var body = await response.Content.ReadAsStringAsync(
                cancellationToken);
            // A token Firebase dropped, or one it never issued.
            if (response.StatusCode == HttpStatusCode.NotFound
                || body.Contains("UNREGISTERED", StringComparison.Ordinal)
                || (response.StatusCode == HttpStatusCode.BadRequest
                    && body.Contains(
                        "\"message.token\"",
                        StringComparison.Ordinal)))
            {
                return PushOutcome.Gone;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                _accessToken = null;
            }

            log.LogWarning(
                "Push: FCM answered {Status}.",
                (int)response.StatusCode);
            return PushOutcome.Failed;
        }
        catch (Exception e) when (Unreached(e, cancellationToken))
        {
            log.LogWarning("Push: FCM not reached ({Error}).", e.Message);
            return PushOutcome.Failed;
        }
    }

    /// <summary>A failure to reach Google, or a reply that makes no
    /// sense, as against the server shutting down.</summary>
    private static bool Unreached(
        Exception e,
        CancellationToken cancellationToken)
    {
        return e is HttpRequestException
                or System.Text.Json.JsonException
                or InvalidOperationException
                or FormatException
            || (e is TaskCanceledException
                && !cancellationToken.IsCancellationRequested);
    }

    /// <summary>A data-only message at high priority, so Android
    /// wakes the app for it even in Doze. Pushes that pile up while
    /// the phone is off collapse into one.</summary>
    public static JsonObject Message(
        string token,
        IReadOnlyDictionary<string, string> data)
    {
        var fields = new JsonObject();
        foreach (var (key, value) in data)
        {
            fields[key] = value;
        }

        return new JsonObject
        {
            ["message"] = new JsonObject
            {
                ["token"] = token,
                ["data"] = fields,
                ["android"] = new JsonObject
                {
                    ["priority"] = "HIGH",
                    ["collapse_key"] = data.GetValueOrDefault("kind") ?? "nudge",
                    ["ttl"] = "86400s",
                },
            },
        };
    }

    private async Task<string> AccessTokenAsync(
        CancellationToken cancellationToken)
    {
        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            var now = clock.GetUtcNow();
            if (_accessToken is { } kept && now < _accessTokenUntil)
            {
                return kept;
            }

            var account = settings.Account;
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                account.TokenUri)
            {
                Content = new FormUrlEncodedContent(
                    new Dictionary<string, string>
                    {
                        ["grant_type"] =
                            "urn:ietf:params:oauth:grant-type:jwt-bearer",
                        ["assertion"] = Assertion(account, now),
                    }),
            };
            using var response = await http.SendAsync(
                request,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"the token server answered {(int)response.StatusCode}");
            }

            var answer = JsonNode.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken));
            var token = answer?["access_token"]?.GetValue<string>()
                ?? throw new HttpRequestException(
                    "the token server sent no access_token");
            var lifetime = answer?["expires_in"]?.GetValue<int>() ?? 3600;
            _accessToken = token;
            _accessTokenUntil = now.AddSeconds(Math.Max(lifetime - 300, 60));
            return token;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    /// <summary>The signed JWT that asks for an access token.
    /// </summary>
    public static string Assertion(
        ServiceAccount account,
        DateTimeOffset now)
    {
        var header = new JsonObject
        {
            ["alg"] = "RS256",
            ["typ"] = "JWT",
            ["kid"] = account.PrivateKeyId,
        };
        var issued = now.ToUnixTimeSeconds();
        var claims = new JsonObject
        {
            ["iss"] = account.ClientEmail,
            ["scope"] = Scope,
            ["aud"] = account.TokenUri,
            ["iat"] = issued,
            ["exp"] = issued + 3600,
        };
        var unsigned = Base64Url(header.ToJsonString())
            + "." + Base64Url(claims.ToJsonString());
        using var rsa = RSA.Create();
        rsa.ImportFromPem(account.PrivateKeyPem);
        var signature = rsa.SignData(
            Encoding.ASCII.GetBytes(unsigned),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        return unsigned + "." + Base64Url(signature);
    }

    private static string Base64Url(string text)
    {
        return Base64Url(Encoding.UTF8.GetBytes(text));
    }

    private static string Base64Url(byte[] bytes)
    {
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
