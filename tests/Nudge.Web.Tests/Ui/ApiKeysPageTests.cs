using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Nudge.Web.Auth;
using Nudge.Web.Data;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The API keys page: the owner makes a key, sees it once, and
/// revokes it. A key itself opens no page, so it cannot make another.
/// </summary>
public sealed class ApiKeysPageTests : IDisposable
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 14, 4, 30, 0, TimeSpan.Zero);

    private readonly WebUiHost _host = new(now: Now);

    public void Dispose()
    {
        _host.Dispose();
    }

    private async Task<UiPage> CreateAsync(string name)
    {
        var page = await UiPage.OpenAsync(_host, "/keys");
        var reply = await page.SubmitAsync("create-key", ("Name", name));
        Assert.Contains("no-store", reply.Headers.CacheControl!.ToString());
        return await UiPage.FromAsync(_host, "/keys", reply);
    }

    private static string? NewKey(UiPage page)
    {
        return page.Document.GetElementById("new-key")?.GetAttribute("value");
    }

    private static List<string> Names(UiPage page, string attribute)
    {
        return page.Document.QuerySelectorAll($"[{attribute}]")
            .Select(e => e.GetAttribute(attribute)!)
            .ToList();
    }

    private static string IdOf(UiPage page, string name)
    {
        return page.Document
            .QuerySelector($"tr[data-key='{name}'] button[name=Key]")!
            .GetAttribute("value")!;
    }

    private Task<HttpResponseMessage> ApiAsync(
        string key,
        string? newItem = null)
    {
        return _host.SendAsync(
            newItem is null ? HttpMethod.Get : HttpMethod.Post,
            "/api/items",
            newItem is null
                ? null
                : new StringContent(
                    new JsonObject { ["title"] = newItem }.ToJsonString(),
                    Encoding.UTF8,
                    "application/json"),
            withCookies: false,
            authorization: $"Bearer {key}");
    }

    [Fact]
    public async Task ANewKey_IsShownOnce_AndOpensTheApi()
    {
        await _host.SignInAsync();

        var made = await CreateAsync("invented-agent");

        var key = NewKey(made)!;
        Assert.StartsWith(ApiTokens.Prefix, key, StringComparison.Ordinal);
        Assert.Equal(["invented-agent"], Names(made, "data-key"));
        Assert.Equal(HttpStatusCode.OK, (await ApiAsync(key)).StatusCode);
        var after = await UiPage.OpenAsync(_host, "/keys");
        Assert.Null(NewKey(after));
        Assert.DoesNotContain(key, after.Html, StringComparison.Ordinal);
        Assert.DoesNotContain(
            ApiTokens.Hash(key),
            made.Html + after.Html,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OneName_SentSeveralTimesAtOnce_MakesOneKey()
    {
        await _host.SignInAsync();
        var page = await UiPage.OpenAsync(_host, "/keys");

        for (var round = 1; round <= 5; round++)
        {
            var replies = await Task.WhenAll(
                Enumerable.Range(0, 4).Select(
                    _ => page.SubmitAsync(
                        "create-key",
                        ("Name", $"invented-{round}"))));

            Assert.All(
                replies,
                reply => Assert.Equal(HttpStatusCode.OK, reply.StatusCode));
            Assert.Equal(round, _host.Count("ApiTokens"));
        }
    }

    [Fact]
    public async Task SpacesInAName_BecomeDashes()
    {
        await _host.SignInAsync();

        var made = await CreateAsync("  Invented agent  two ");

        Assert.Equal(["Invented-agent-two"], Names(made, "data-key"));
    }

    [Theory]
    [InlineData("", "A name is 1 to 64")]
    [InlineData("slash/name", "A name is 1 to 64")]
    [InlineData("Invented-Agent", "already exists")]
    [InlineData("phone-20260101-123456-abcdef", "phone sign-in")]
    public async Task ABadName_IsRefused_AndKeptInTheField(
        string name,
        string why)
    {
        await _host.SignInAsync();
        await _host.CreateTokenAsync("invented-agent");

        var page = await CreateAsync(name);

        Assert.Null(NewKey(page));
        Assert.Contains(why, Assert.Single(page.Texts("form .error:not([hidden])")));
        Assert.Equal(name, page.Fields("create-key")["Name"]);
        Assert.Equal(1, _host.Count("ApiTokens"));
    }

    [Fact]
    public async Task Revoking_StopsOnlyThatKey_AndSaysSo()
    {
        await _host.SignInAsync();
        var first = NewKey(await CreateAsync("invented-one"))!;
        var second = NewKey(await CreateAsync("invented-two"))!;
        var page = await UiPage.OpenAsync(_host, "/keys");
        var fields = page.Fields("revoke-key");
        var id = IdOf(page, "invented-one");

        var reply = await page.SendAsync(fields, ("Key", id));
        var again = await page.SendAsync(fields, ("Key", id));

        Assert.Equal(HttpStatusCode.Redirect, reply.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        var said = await UiPage.OpenAsync(
            _host,
            reply.Headers.Location!.OriginalString);
        Assert.Equal(
            ["Revoked invented-one. It no longer works."],
            said.Texts(".notice"));
        Assert.Equal(["invented-two"], Names(said, "data-key"));
        Assert.Equal(["invented-one"], Names(said, "data-revoked-key"));
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await ApiAsync(first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ApiAsync(second)).StatusCode);
    }

    [Fact]
    public async Task AKeysLastChange_IsShown()
    {
        await _host.SignInAsync();
        var used = await _host.CreateTokenAsync("invented-used");
        await _host.CreateTokenAsync("invented-unused");
        Assert.Equal(
            HttpStatusCode.Created,
            (await ApiAsync(used, "Invented item")).StatusCode);
        _host.Factory.Clock!.Now = Now + TimeSpan.FromMinutes(5);
        await ApiAsync(used, "Invented item two");

        var page = await UiPage.OpenAsync(_host, "/keys");

        var cells = page.Texts("tr[data-key] [data-label='Last change']");
        Assert.Matches(@"\b\d\d?:35\b", cells[0]);
        Assert.Equal("None yet", cells[1]);
    }

    [Fact]
    public async Task APhonesToken_IsNotListed_AndCannotBeRevokedHere()
    {
        await _host.SignInAsync();
        string token;
        Guid id;
        using (var scope = _host.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<NudgeDbContext>();
            (token, var row) = await ApiTokens.CreateAsync(
                db,
                PhoneSignIn.TokenName("Invented Phone", Now),
                Now);
            id = row.Id;
        }

        var page = await UiPage.OpenAsync(_host, "/keys");
        await page.SubmitAsync("revoke-key", ("Key", id.ToString()));

        Assert.Equal(["There are no active keys."], page.Texts("p.empty"));
        Assert.Equal(HttpStatusCode.OK, (await ApiAsync(token)).StatusCode);
    }

    // A key must not be able to make or revoke keys.
    [Fact]
    public async Task AKey_DoesNotOpenThePage()
    {
        var key = await _host.CreateTokenAsync("invented-agent");

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            var reply = await _host.SendAsync(
                method,
                "/keys",
                method == HttpMethod.Get
                    ? null
                    : new FormUrlEncodedContent(
                        new Dictionary<string, string>
                        {
                            ["_handler"] = "create-key",
                            ["Name"] = "invented-second",
                        }),
                withCookies: false,
                authorization: $"Bearer {key}");

            Assert.NotEqual(HttpStatusCode.OK, reply.StatusCode);
        }

        Assert.Equal(1, _host.Count("ApiTokens"));
    }

    [Fact]
    public async Task WithADamagedAddress_StillOpens()
    {
        await _host.SignInAsync();

        var page = await UiPage.OpenAsync(_host, "/keys?revoked=not-an-id");

        Assert.Empty(page.Texts(".notice"));
    }
}
