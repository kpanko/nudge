using System.Net;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Nudge.Web.Api;
using Nudge.Web.Auth;
using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The web UI's writes from a page that updates in place, made as
/// its circuit makes them: in a scope where the circuit is open, with
/// the circuit's user and no request. Each is the API's write,
/// recorded as made by <c>web</c> and undoable, kept against its key,
/// so the same write sent again is carried out once; only the owner
/// can make one. The browser tests (InPlaceTests) drive the pages.
/// </summary>
public sealed class InPlaceWriteTests : IAsyncLifetime
{
    /// <summary>Midday in New York on Friday 13 November 2026.
    /// </summary>
    private static readonly DateTimeOffset Now =
        new(2026, 11, 13, 17, 0, 0, TimeSpan.Zero);

    private readonly WebUiHost _host = new(now: Now);

    public async Task InitializeAsync()
    {
        await _host.SignInAsync();
    }

    public Task DisposeAsync()
    {
        _host.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>The owner as a circuit knows them.</summary>
    private static ClaimsPrincipal Owner()
    {
        return new ClaimsPrincipal(
            new ClaimsIdentity(
                [
                    new Claim(
                        OwnerAuthentication.EmailClaim,
                        WebUiHost.OwnerEmail),
                    new Claim(
                        OwnerAuthentication.SubjectClaim,
                        WebUiHost.OwnerSubject),
                ],
                OwnerAuthentication.IdentityType));
    }

    /// <summary>A circuit's scope: open, with this user.</summary>
    private async Task<AsyncServiceScope> CircuitAsync(
        ClaimsPrincipal? user = null)
    {
        var scope = _host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await services
            .GetRequiredService<InPlaceCircuit>()
            .OnCircuitOpenedAsync(null!, CancellationToken.None);
        var authentication = (IHostEnvironmentAuthenticationStateProvider)
            services.GetRequiredService<AuthenticationStateProvider>();
        authentication.SetAuthenticationState(
            Task.FromResult(new AuthenticationState(user ?? Owner())));
        return scope;
    }

    private async Task<WebWriteResult> InCircuitAsync(
        Func<WebWrites, Task<WebWriteResult>> write,
        ClaimsPrincipal? user = null)
    {
        await using var scope = await CircuitAsync(user);
        return await write(
            scope.ServiceProvider.GetRequiredService<WebWrites>());
    }

    /// <summary>The write was recorded as the newest change, made by
    /// the web UI, and kept under the API endpoint's method and path.
    /// </summary>
    private long AssertWebChange(
        WebWriteResult result,
        string description,
        string method,
        string path)
    {
        Assert.Null(result.Error);
        var last = _host.LastChange()!.Value;
        Assert.Equal(result.ChangeId, last.Id);
        Assert.Equal("web", last.Source);
        Assert.Equal(description, last.Description);
        Assert.Equal((method, path), _host.LastRecord()!.Value);
        return last.Id;
    }

    private async Task UndoAsync(long changeId)
    {
        var undo = await InCircuitAsync(
            writes => writes.UndoAsync(WebWrites.NewKey(), changeId));
        AssertWebChange(
            undo,
            "Undo change",
            "POST",
            $"/api/changes/{changeId}/undo");
    }

    private Task<Guid> WeeklyAsync()
    {
        return _host.CreateItemAsync(
            """
            {
              "title": "Water the ferns",
              "list": "nextAction",
              "due": { "date": "2026-11-13" },
              "repeat": { "rule": "FREQ=WEEKLY;BYDAY=FR",
                          "mode": "fixedSchedule" }
            }
            """);
    }

    [Fact]
    public async Task Capture_PutsTheItemInTheInbox_AndUndoTakesItOut()
    {
        var result = await InCircuitAsync(
            writes => writes.CaptureAsync(WebWrites.NewKey(), "Book the dentist"));

        var change = AssertWebChange(result, "Create item", "POST", "/api/items");
        Assert.Contains(
            "Book the dentist",
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"));

        await UndoAsync(change);
        Assert.Empty(
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"));
    }

    // Replaces the form test of the same name in UiOperationTests:
    // the inbox's processing updates in place.
    [Fact]
    public async Task Process_MovesTheItemOutOfTheInbox_AndUndoBringsItBack()
    {
        var id = await _host.CreateItemAsync("""{"title":"Call the plumber"}""");
        var project = await _host.CreateAsync("/api/projects", "House");
        var before = await _host.ItemJsonAsync(id);

        var result = await InCircuitAsync(
            writes => writes.EditAsync(
                WebWrites.NewKey(),
                id,
                new ItemPatch
                {
                    List = Nudge.Core.ItemState.WaitingFor,
                    ProjectId = project,
                    DeferUntil = new DateOnly(2026, 11, 16),
                },
                new HashSet<string> { "list", "projectId", "deferUntil" }));

        var change = AssertWebChange(result, "Edit item", "PATCH", $"/api/items/{id}");
        var item = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
        Assert.Equal("waitingFor", item["list"]!.GetValue<string>());
        Assert.Equal(project.ToString(), item["projectId"]!.GetValue<string>());
        Assert.Equal("2026-11-16", item["deferUntil"]!.GetValue<string>());
        Assert.Empty(
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"));

        await UndoAsync(change);
        Assert.Equal(before, await _host.ItemJsonAsync(id));
    }

    [Fact]
    public async Task Complete_FinishesTheItem_AndUndoReopensIt()
    {
        var id = await _host.CreateItemAsync(
            """{"title":"Post the parcel","list":"nextAction"}""");
        var before = await _host.ItemJsonAsync(id);

        var result = await InCircuitAsync(
            writes => writes.CompleteAsync(WebWrites.NewKey(), id, null));

        var change = AssertWebChange(
            result,
            "Complete item",
            "POST",
            $"/api/items/{id}/complete");
        var item = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
        Assert.NotNull(item["completedAt"]);
        Assert.Empty(
            (await UiPage.OpenAsync(_host, "/next")).Texts("li.item > a"));

        await UndoAsync(change);
        Assert.Equal(before, await _host.ItemJsonAsync(id));
    }

    [Fact]
    public async Task SameWriteSentTwice_IsCarriedOutOnce()
    {
        var key = WebWrites.NewKey();
        var changes = _host.Count("Changes");

        var first = await InCircuitAsync(
            writes => writes.CaptureAsync(key, "Buy stamps"));
        var second = await InCircuitAsync(
            writes => writes.CaptureAsync(key, "Buy stamps"));

        Assert.Null(second.Error);
        Assert.Equal(first.ChangeId, second.ChangeId);
        Assert.Equal(changes + 1, _host.Count("Changes"));
        Assert.Single(
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"),
            "Buy stamps");
    }

    [Fact]
    public async Task SameKey_WithAnotherWrite_IsRefused()
    {
        var key = WebWrites.NewKey();
        await InCircuitAsync(writes => writes.CaptureAsync(key, "Buy stamps"));
        var changes = _host.Count("Changes");

        var again = await InCircuitAsync(
            writes => writes.CaptureAsync(key, "Buy envelopes"));

        Assert.Contains("already sent", again.Error, StringComparison.Ordinal);
        Assert.Equal(changes, _host.Count("Changes"));
    }

    // A key the API stored under a name like the web UI's is not the
    // circuit's to replay: its fingerprint is the API request's.
    [Fact]
    public async Task KeyStoredByTheApi_IsNotReplayed()
    {
        var hex = WebWrites.NewKey();
        var token = await _host.CreateTokenAsync("agent");
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/items")
        {
            Content = new StringContent(
                """{"title":"Buy stamps"}""",
                System.Text.Encoding.UTF8,
                "application/json"),
        };
        message.Headers.Add("Authorization", $"Bearer {token}");
        message.Headers.Add("Idempotency-Key", $"web-{hex}");
        Assert.Equal(
            HttpStatusCode.Created,
            (await _host.Client.SendAsync(message)).StatusCode);
        var changes = _host.Count("Changes");

        var result = await InCircuitAsync(
            writes => writes.CaptureAsync(hex, "Buy stamps"));

        Assert.Contains("already sent", result.Error, StringComparison.Ordinal);
        Assert.Equal(changes, _host.Count("Changes"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-key")]
    [InlineData("0123456789abcdef0123456789abcdeg")]
    public async Task KeyThatIsNotTheUis_IsRefused(string key)
    {
        var changes = _host.Count("Changes");

        var result = await InCircuitAsync(
            writes => writes.CaptureAsync(key, "Buy stamps"));

        Assert.NotNull(result.Error);
        Assert.Equal(changes, _host.Count("Changes"));
    }

    [Fact]
    public async Task Refusal_IsReturned_AndNothingIsWritten()
    {
        var changes = _host.Count("Changes");

        var result = await InCircuitAsync(
            writes => writes.CaptureAsync(WebWrites.NewKey(), ""));

        Assert.StartsWith("Title:", result.Error, StringComparison.Ordinal);
        Assert.Equal(changes, _host.Count("Changes"));
    }

    // A circuit opened by someone who is not the owner, or whose user
    // is a token's, writes nothing.
    [Fact]
    public async Task UserWhoIsNotTheOwner_IsRefused_AndNothingIsWritten()
    {
        var changes = _host.Count("Changes");

        foreach (var user in new[]
        {
            new ClaimsPrincipal(new ClaimsIdentity()),
            new ClaimsPrincipal(
                new ClaimsIdentity(
                    [new Claim(OwnerAuthentication.EmailClaim, "x@example.test")],
                    "Cookies")),
        })
        {
            var result = await InCircuitAsync(
                writes => writes.CaptureAsync(WebWrites.NewKey(), "Buy stamps"),
                user);

            Assert.Contains("signed out", result.Error, StringComparison.Ordinal);
        }

        Assert.Equal(changes, _host.Count("Changes"));
        Assert.Equal(0, _host.Count("Items"));
    }

    // The circuit's user was read when it connected; the owner the
    // configuration allows is read again on every write, as it is for
    // the cookie on every request.
    [Fact]
    public async Task OwnerChangedWhileConnected_IsRefused()
    {
        await using var scope = await CircuitAsync();
        var writes = scope.ServiceProvider.GetRequiredService<WebWrites>();
        _host.Services
            .GetRequiredService<Microsoft.Extensions.Configuration
                .IConfiguration>()[OwnerSignIn.EmailSetting] =
            "new-owner@example.test";

        var result = await writes.CaptureAsync(WebWrites.NewKey(), "Buy stamps");

        Assert.Contains("signed out", result.Error, StringComparison.Ordinal);
        Assert.Equal(0, _host.Count("Items"));
    }

    // The first named M1 regression test, from a page that updates in
    // place: one completion moves a repeating item on by exactly one
    // occurrence, however often it is sent, and a completion of the
    // occurrence already done is refused.
    [Fact]
    public async Task CompletingARepeatingItem_AdvancesItExactlyOnce()
    {
        var id = await WeeklyAsync();
        var key = WebWrites.NewKey();
        var shown = new DateOnly(2026, 11, 13);

        var first = await InCircuitAsync(
            writes => writes.CompleteAsync(key, id, shown));
        var again = await InCircuitAsync(
            writes => writes.CompleteAsync(key, id, shown));
        var stale = await InCircuitAsync(
            writes => writes.CompleteAsync(WebWrites.NewKey(), id, shown));

        AssertWebChange(first, "Complete item", "POST", $"/api/items/{id}/complete");
        Assert.Equal(first.ChangeId, again.ChangeId);
        Assert.Contains(
            "not the current one",
            stale.Error,
            StringComparison.Ordinal);
        var item = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
        Assert.Equal("2026-11-20", item["due"]!["date"]!.GetValue<string>());
        Assert.Equal(
            "FREQ=WEEKLY;BYDAY=FR",
            item["repeat"]!["rule"]!.GetValue<string>());
        Assert.Null(item["completedAt"]);
    }

    // The circuit's endpoints take the pages' rule: the owner signed
    // in, or off to sign in.
    [Theory]
    [InlineData("/_blazor/negotiate?negotiateVersion=1")]
    [InlineData("/_blazor/initializers")]
    [InlineData("/_blazor?id=not-a-connection")]
    public async Task Circuit_NeedsTheOwner(string path)
    {
        var anonymous = path.Contains("negotiate", StringComparison.Ordinal)
            ? await _host.SendAsync(
                HttpMethod.Post,
                path,
                new StringContent(""),
                withCookies: false)
            : await _host.SendAsync(
                HttpMethod.Get,
                path,
                null,
                withCookies: false);

        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.StartsWith(
            "https://localhost/signin?returnUrl=",
            anonymous.Headers.Location!.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Circuit_OpensForTheOwner()
    {
        var reply = await _host.SendAsync(
            HttpMethod.Post,
            "/_blazor/negotiate?negotiateVersion=1",
            new StringContent(""));

        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
    }
}
