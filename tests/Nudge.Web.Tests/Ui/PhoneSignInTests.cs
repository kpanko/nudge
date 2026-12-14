using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Nudge.Web.Auth;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// Signing in the Android app with the owner's Google account (see
/// <see cref="PhoneSignIn"/>): the page needs the owner, gives a
/// code only for a well-formed challenge, and a code buys one token,
/// once, with the right verifier, within five minutes.
/// </summary>
public sealed class PhoneSignInTests : IDisposable
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 14, 4, 30, 0, TimeSpan.Zero);

    // Invented: 43 characters, as the app makes them.
    private const string Verifier =
        "invented-verifier-0123456789abcdefghijklmnopq";

    private readonly WebUiHost _host = new(now: Now);

    public void Dispose()
    {
        _host.Dispose();
    }

    private static string StartPath(string challenge)
    {
        return PhoneSignIn.StartPath + "?challenge="
            + Uri.EscapeDataString(challenge);
    }

    /// <summary>Opens the page signed in and returns the code its
    /// button hands to the app.</summary>
    private async Task<string> CodeAsync(string verifier = Verifier)
    {
        var challenge = PhoneSignIn.ChallengeOf(verifier);
        var page = await _host.GetAsync(StartPath(challenge));
        var html = await page.Content.ReadAsStringAsync();
        Assert.True(page.StatusCode == HttpStatusCode.OK, html);
        var match = Regex.Match(
            html,
            "href=\"intent://signed-in\\?code=([A-Za-z0-9_-]+)"
                + "&amp;challenge=" + challenge
                + "#Intent;scheme=nudge;package=nudge\\.android;end\"");
        Assert.True(match.Success, html);
        return match.Groups[1].Value;
    }

    private Task<HttpResponseMessage> ExchangeAsync(
        string code,
        string verifier = Verifier)
    {
        return _host.SendAsync(
            HttpMethod.Post,
            PhoneSignIn.TokenPath,
            new StringContent(
                new JsonObject
                {
                    ["code"] = code,
                    ["verifier"] = verifier,
                }.ToJsonString(),
                Encoding.UTF8,
                "application/json"),
            withCookies: false);
    }

    // RFC 7636, appendix B; the app's test checks the same pair.
    [Fact]
    public void Challenge_IsS256AsTheRfcExampleGivesIt()
    {
        Assert.Equal(
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            PhoneSignIn.ChallengeOf(
                "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    [Fact]
    public async Task ThePage_WithoutTheOwner_SendsToSignIn()
    {
        var page = await _host.GetAsync(
            StartPath(PhoneSignIn.ChallengeOf(Verifier)),
            withCookies: false);

        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.StartsWith(
            "https://localhost/signin?returnUrl=",
            page.Headers.Location!.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheOwner_GetsATokenThatOpensTheApi()
    {
        await _host.SignInAsync();
        var code = await CodeAsync();

        var reply = await ExchangeAsync(code);
        var body = JsonNode.Parse(await reply.Content.ReadAsStringAsync())!;

        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        var token = body["token"]!.GetValue<string>();
        Assert.StartsWith(
            "phone-20261114-043000-",
            body["name"]!.GetValue<string>(),
            StringComparison.Ordinal);
        var sync = await _host.SendAsync(
            HttpMethod.Get,
            "/api/sync",
            withCookies: false,
            authorization: $"Bearer {token}");
        Assert.Equal(HttpStatusCode.OK, sync.StatusCode);
    }

    private Task<HttpResponseMessage> SyncWithAsync(string token)
    {
        return _host.SendAsync(
            HttpMethod.Get,
            "/api/sync",
            withCookies: false,
            authorization: $"Bearer {token}");
    }

    private async Task<string> PhoneTokenAsync()
    {
        var reply = await ExchangeAsync(await CodeAsync());
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        var body = JsonNode.Parse(await reply.Content.ReadAsStringAsync())!;
        return body["token"]!.GetValue<string>();
    }

    [Fact]
    public async Task SigningInAgain_RevokesTheEarlierPhoneToken()
    {
        await _host.SignInAsync();
        var byHand = await _host.CreateTokenAsync("invented-agent");
        var first = await PhoneTokenAsync();
        _host.Factory.Clock!.Now = Now + TimeSpan.FromMinutes(1);

        var second = await PhoneTokenAsync();

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await SyncWithAsync(first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(second)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(byHand)).StatusCode);
    }

    [Fact]
    public async Task ThePage_ShowsWhoIsSigningIn_AndIsNotKept()
    {
        await _host.SignInAsync();

        var page = await _host.GetAsync(
            StartPath(PhoneSignIn.ChallengeOf(Verifier)));

        Assert.Contains(
            WebUiHost.OwnerEmail,
            await page.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
        Assert.Contains("no-store", page.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task ACode_WorksOnce()
    {
        await _host.SignInAsync();
        var code = await CodeAsync();

        Assert.Equal(HttpStatusCode.OK, (await ExchangeAsync(code)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await ExchangeAsync(code)).StatusCode);
    }

    [Fact]
    public async Task AWrongVerifier_GetsNothing_AndUsesTheCodeUp()
    {
        await _host.SignInAsync();
        var code = await CodeAsync();
        var tokens = _host.Count("ApiTokens");

        var wrong = await ExchangeAsync(
            code,
            "another-invented-verifier-0123456789abcdefgh");
        var right = await ExchangeAsync(code);

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, right.StatusCode);
        Assert.Equal(tokens, _host.Count("ApiTokens"));
    }

    [Fact]
    public async Task ACode_ExpiresAfterFiveMinutes()
    {
        await _host.SignInAsync();
        var code = await CodeAsync();
        _host.Factory.Clock!.Now = Now + PhoneSignIn.CodeLifetime;

        var reply = await ExchangeAsync(code);

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("not base64url, but forty-three characters!!")]
    public async Task ABadChallenge_GetsNoCode(string challenge)
    {
        await _host.SignInAsync();

        var page = await _host.GetAsync(StartPath(challenge));
        var html = await page.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        Assert.DoesNotContain("intent://", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnknownCode_GetsNothing()
    {
        var reply = await ExchangeAsync("invented-code");

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
    }
}
