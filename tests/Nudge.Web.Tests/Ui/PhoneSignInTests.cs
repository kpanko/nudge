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
                + "#Intent;scheme=nudge;package=io\\.github\\.kpanko\\.nudge;end\"");
        Assert.True(match.Success, html);
        return match.Groups[1].Value;
    }

    private Task<HttpResponseMessage> ExchangeAsync(
        string code,
        string verifier = Verifier,
        string? device = null,
        string? replaces = null)
    {
        var body = new JsonObject
        {
            ["code"] = code,
            ["verifier"] = verifier,
        };
        if (device is not null)
        {
            body["device"] = device;
        }

        if (replaces is not null)
        {
            body["replaces"] = replaces;
        }

        return _host.SendAsync(
            HttpMethod.Post,
            PhoneSignIn.TokenPath,
            new StringContent(
                body.ToJsonString(),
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

    private async Task<string> PhoneTokenAsync(
        string? device = null,
        string? replaces = null)
    {
        var reply = await ExchangeAsync(
            await CodeAsync(),
            device: device,
            replaces: replaces);
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        var body = JsonNode.Parse(await reply.Content.ReadAsStringAsync())!;
        return body["token"]!.GetValue<string>();
    }

    [Fact]
    public async Task TwoPhones_BothStaySignedIn()
    {
        await _host.SignInAsync();
        var byHand = await _host.CreateTokenAsync("invented-agent");
        var first = await PhoneTokenAsync();
        _host.Factory.Clock!.Now = Now + TimeSpan.FromMinutes(1);

        var second = await PhoneTokenAsync();

        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(second)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(byHand)).StatusCode);
    }

    [Fact]
    public async Task SigningInAgain_WithTheEarlierToken_SignsOutOnlyThat()
    {
        await _host.SignInAsync();
        var phoneA = await PhoneTokenAsync();
        var phoneB = await PhoneTokenAsync();

        var phoneAAgain = await PhoneTokenAsync(replaces: phoneA);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await SyncWithAsync(phoneA)).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await SyncWithAsync(phoneAAgain)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(phoneB)).StatusCode);
    }

    [Fact]
    public async Task Replaces_LeavesATokenMadeByHandAlone()
    {
        await _host.SignInAsync();
        var byHand = await _host.CreateTokenAsync("invented-agent");

        await PhoneTokenAsync(replaces: byHand);

        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(byHand)).StatusCode);
    }

    [Fact]
    public async Task Replaces_WithAnUnknownToken_StillSignsIn()
    {
        await _host.SignInAsync();

        var token = await PhoneTokenAsync(replaces: "nudge_invented");

        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(token)).StatusCode);
    }

    [Fact]
    public async Task ThePhonesName_GoesInTheTokensName()
    {
        await _host.SignInAsync();

        var reply = await ExchangeAsync(
            await CodeAsync(),
            device: "Invented Phone 8 (Pro)");
        var body = JsonNode.Parse(await reply.Content.ReadAsStringAsync())!;

        Assert.StartsWith(
            "phone-Invented-Phone-8-Pro-20261114-043000-",
            body["name"]!.GetValue<string>(),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("  ", "")]
    [InlineData("--", "")]
    [InlineData("Pixel 8", "Pixel-8")]
    [InlineData("é Ünïcode 9", "n-code-9")]
    [InlineData(
        "An invented phone with a very long name",
        "An-invented-phone-with-a")]
    [InlineData("An invented phonee with x", "An-invented-phonee-with")]
    public void Label_KeepsLettersAndDigits_AndIsShort(
        string? device,
        string label)
    {
        Assert.Equal(label, PhoneSignIn.Label(device));
    }

    [Theory]
    [InlineData("Invented Phone 8")]
    [InlineData("")]
    public void LabelOf_ReadsBackTheLabel(string device)
    {
        var name = PhoneSignIn.TokenName(device, Now);

        Assert.Equal(device, PhoneTokens.LabelOf(name));
    }

    [Theory]
    [InlineData("planning-agent")]
    [InlineData("phone-something-else")]
    public void LabelOf_OtherNames_IsEmpty(string name)
    {
        Assert.Equal("", PhoneTokens.LabelOf(name));
    }

    [Fact]
    public async Task ThePhonesPage_ListsEachPhone_AndSignsOneOut()
    {
        await _host.SignInAsync();
        var byHand = await _host.CreateTokenAsync("invented-agent");
        var first = await PhoneTokenAsync(device: "Invented Phone A");
        _host.Factory.Clock!.Now = Now + TimeSpan.FromMinutes(1);
        var second = await PhoneTokenAsync(device: "Invented Phone B");

        var page = await UiPage.OpenAsync(_host, "/phones");
        var rows = page.Texts("tr[data-phone] td:first-child");
        Assert.Equal(
            ["Invented Phone A no pushes yet", "Invented Phone B no pushes yet"],
            rows);
        var names = page.Document.QuerySelectorAll("tr[data-phone]")
            .Select(row => row.GetAttribute("data-phone")!)
            .ToList();
        var ids = PhoneIds(page);

        var reply = await page.SubmitAsync("sign-out", ("Phone", ids[0]));

        Assert.Equal(HttpStatusCode.Redirect, reply.StatusCode);
        var said = await UiPage.OpenAsync(
            _host,
            reply.Headers.Location!.OriginalString);
        Assert.Equal(
            [
                "Signed out Invented Phone A. It stops syncing until it"
                    + " signs in again.",
            ],
            said.Texts(".notice"));
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await SyncWithAsync(first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(second)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(byHand)).StatusCode);
        var after = await UiPage.OpenAsync(_host, "/phones");
        Assert.Equal(
            [names[1]],
            after.Document.QuerySelectorAll("tr[data-phone]")
                .Select(row => row.GetAttribute("data-phone")!)
                .ToList());
    }

    private static List<string> PhoneIds(UiPage page)
    {
        return page.Document
            .QuerySelectorAll("tr[data-phone] button[name=Phone]")
            .Select(button => button.GetAttribute("value")!)
            .ToList();
    }

    [Fact]
    public async Task ThePhonesPage_SentAgainFromAnOldPage_StillGoesBack()
    {
        await _host.SignInAsync();
        await PhoneTokenAsync(device: "Invented Phone A");
        var page = await UiPage.OpenAsync(_host, "/phones");
        var id = PhoneIds(page)[0];
        var fields = page.Fields("sign-out");

        var first = await page.SendAsync(fields, ("Phone", id));
        var again = await page.SendAsync(fields, ("Phone", id));

        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        Assert.Equal(
            ["No phone is signed in."],
            (await UiPage.OpenAsync(_host, "/phones")).Texts("p.empty"));
    }

    [Fact]
    public async Task ThePhonesPage_LeavesOutAHandMadePhoneName()
    {
        await _host.SignInAsync();
        var byHand = await _host.CreateTokenAsync("phone-invented-manual");

        var page = await UiPage.OpenAsync(_host, "/phones");
        await PhoneTokenAsync(replaces: byHand);

        Assert.Equal(["No phone is signed in."], page.Texts("p.empty"));
        Assert.Equal(HttpStatusCode.OK, (await SyncWithAsync(byHand)).StatusCode);
    }

    [Fact]
    public async Task ThePhonesPage_WithNoPhone_SaysSo()
    {
        await _host.SignInAsync();

        var page = await UiPage.OpenAsync(_host, "/phones");

        Assert.Equal(["No phone is signed in."], page.Texts("p.empty"));
    }

    [Fact]
    public async Task ThePhonesPage_WithADamagedAddress_StillOpens()
    {
        await _host.SignInAsync();

        var page = await UiPage.OpenAsync(_host, "/phones?out=not-an-id");

        Assert.Empty(page.Texts(".notice"));
        Assert.Equal(["No phone is signed in."], page.Texts("p.empty"));
    }

    private Task<HttpResponseMessage> RegisterPushAsync(
        string token,
        string pushToken)
    {
        return _host.SendAsync(
            HttpMethod.Post,
            "/api/push/devices",
            new StringContent(
                new JsonObject { ["token"] = pushToken }.ToJsonString(),
                Encoding.UTF8,
                "application/json"),
            withCookies: false,
            authorization: $"Bearer {token}");
    }

    [Fact]
    public async Task SigningOut_ForgetsThePhonesPushToken()
    {
        await _host.SignInAsync();
        var first = await PhoneTokenAsync();
        var second = await PhoneTokenAsync();
        Assert.Equal(
            HttpStatusCode.OK,
            (await RegisterPushAsync(first, "invented-push-a")).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await RegisterPushAsync(second, "invented-push-b")).StatusCode);
        var page = await UiPage.OpenAsync(_host, "/phones");
        Assert.Empty(page.Texts("tr[data-phone] .fact"));

        await PhoneTokenAsync(replaces: first);

        Assert.Equal(1, _host.Count("PushDevices"));
    }

    [Fact]
    public async Task OnePushToken_SentUnderTwoTokensAtOnce_IsKeptOnce()
    {
        await _host.SignInAsync();
        var tokens = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            tokens.Add(await PhoneTokenAsync());
        }

        for (var round = 0; round < 5; round++)
        {
            var push = $"invented-push-{round}";
            var replies = await Task.WhenAll(
                tokens.Select(token => RegisterPushAsync(token, push)));

            Assert.All(
                replies,
                reply => Assert.Equal(HttpStatusCode.OK, reply.StatusCode));
            Assert.Equal(1, _host.Count("PushDevices"));
        }
    }

    [Fact]
    public async Task OnePushToken_UnderANewSignIn_IsKeptOnce()
    {
        await _host.SignInAsync();
        var before = await PhoneTokenAsync();
        await RegisterPushAsync(before, "invented-push-a");
        // An earlier sign-in on the same phone that was not
        // signed out, as sign-ins before this change left them.
        var after = await PhoneTokenAsync();

        await RegisterPushAsync(after, "invented-push-a");

        Assert.Equal(1, _host.Count("PushDevices"));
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
