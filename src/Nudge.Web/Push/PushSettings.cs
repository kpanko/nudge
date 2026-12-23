using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nudge.Web.Push;

/// <summary>
/// What the server needs to send pushes through Firebase Cloud
/// Messaging, read from two settings that hold the files the
/// Firebase console gives: <see cref="ServiceAccountSetting"/> the
/// service account's key, which signs the server's requests, and
/// <see cref="GoogleServicesSetting"/> the app's
/// google-services.json, whose values the phone fetches from
/// GET /api/push/config. Each holds the file's JSON or base64 of
/// it. Both are secrets of the deployment, never files in the
/// repository.
/// </summary>
public sealed record PushSettings(
    ServiceAccount Account,
    PhoneFirebaseConfig Phone)
{
    public const string ServiceAccountSetting = "Push:ServiceAccount";
    public const string GoogleServicesSetting = "Push:GoogleServices";

    /// <summary>The app's package name, as in google-services.json.
    /// </summary>
    public const string PackageName = "io.github.kpanko.nudge";

    /// <summary>
    /// The settings, or null if push is not set up: neither setting
    /// is there. If only one is, or one cannot be read, push stays
    /// off and <paramref name="problem"/> says why; the app still
    /// starts.
    /// </summary>
    public static PushSettings? From(
        IConfiguration configuration,
        out string? problem)
    {
        var account = configuration[ServiceAccountSetting];
        var services = configuration[GoogleServicesSetting];
        problem = null;
        if (string.IsNullOrWhiteSpace(account)
            && string.IsNullOrWhiteSpace(services))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(account)
            || string.IsNullOrWhiteSpace(services))
        {
            problem = $"Push needs both {ServiceAccountSetting} and"
                + $" {GoogleServicesSetting}.";
            return null;
        }

        try
        {
            return new PushSettings(
                ServiceAccount.Parse(Text(account)),
                PhoneFirebaseConfig.Parse(Text(services)));
        }
        catch (Exception e) when (e is JsonException
            or FormatException
            or InvalidOperationException)
        {
            problem = e.Message;
            return null;
        }
    }

    /// <summary>A file's text as given, or base64 of it, which
    /// passes through any shell unharmed.</summary>
    private static string Text(string value)
    {
        var trimmed = value.Trim();
        return trimmed.StartsWith('{')
            ? trimmed
            : System.Text.Encoding.UTF8.GetString(
                Convert.FromBase64String(trimmed));
    }

    internal static string Required(JsonNode? node, string path)
    {
        return node is JsonValue value
            && value.TryGetValue<string>(out var text)
            && !string.IsNullOrWhiteSpace(text)
                ? text
                : throw new FormatException($"{path} is missing.");
    }
}

/// <summary>The parts of a service account's key file that sign
/// the server's requests to Firebase.</summary>
public sealed record ServiceAccount(
    string ProjectId,
    string ClientEmail,
    string PrivateKeyId,
    string PrivateKeyPem,
    string TokenUri)
{
    public static ServiceAccount Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject
            ?? throw new FormatException(
                "The service account is not a JSON object.");
        var key = PushSettings.Required(root["private_key"], "private_key");
        try
        {
            // A public key imports too, and fails only when signing.
            using var rsa = System.Security.Cryptography.RSA.Create();
            rsa.ImportFromPem(key);
            rsa.SignData(
                [0],
                System.Security.Cryptography.HashAlgorithmName.SHA256,
                System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        }
        catch (Exception e) when (e is ArgumentException
            or System.Security.Cryptography.CryptographicException)
        {
            throw new FormatException(
                "The service account's private_key is not an RSA"
                + " private key.");
        }

        return new ServiceAccount(
            PushSettings.Required(root["project_id"], "project_id"),
            PushSettings.Required(root["client_email"], "client_email"),
            PushSettings.Required(root["private_key_id"], "private_key_id"),
            key,
            root["token_uri"] is JsonValue uri
                && uri.TryGetValue<string>(out var text)
                    ? text
                    : "https://oauth2.googleapis.com/token");
    }
}

/// <summary>What the phone needs to start Firebase: the values of
/// google-services.json for the app. None of them is a secret that
/// lets anyone send pushes.</summary>
/// <param name="ProjectId">The Firebase project.</param>
/// <param name="ApplicationId">The app's id in the project.</param>
/// <param name="ApiKey">The app's API key.</param>
/// <param name="SenderId">The project number.</param>
public sealed record PhoneFirebaseConfig(
    string ProjectId,
    string ApplicationId,
    string ApiKey,
    string SenderId)
{
    public static PhoneFirebaseConfig Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject
            ?? throw new FormatException(
                "google-services.json is not a JSON object.");
        var project = root["project_info"];
        var client = (root["client"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .FirstOrDefault(
                c => c["client_info"]?["android_client_info"]
                        ?["package_name"] is JsonValue name
                    && name.TryGetValue<string>(out var text)
                    && text == PushSettings.PackageName)
            ?? throw new FormatException(
                "google-services.json has no Android app"
                + $" {PushSettings.PackageName}.");
        return new PhoneFirebaseConfig(
            PushSettings.Required(
                project?["project_id"],
                "project_info.project_id"),
            PushSettings.Required(
                client["client_info"]?["mobilesdk_app_id"],
                "client_info.mobilesdk_app_id"),
            PushSettings.Required(
                (client["api_key"] as JsonArray)
                    ?.FirstOrDefault()?["current_key"],
                "api_key.current_key"),
            PushSettings.Required(
                project?["project_number"],
                "project_info.project_number"));
    }
}
