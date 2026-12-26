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

    private async Task UndoAsync(
        long changeId,
        string undone)
    {
        var undo = await InCircuitAsync(
            writes => writes.UndoAsync(WebWrites.NewKey(), changeId));
        AssertWebChange(
            undo,
            "Undid: " + undone,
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

        var change = AssertWebChange(
            result,
            "Added 'Book the dentist' to the inbox",
            "POST",
            "/api/items");
        Assert.Contains(
            "Book the dentist",
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"));

        await UndoAsync(change, "Added 'Book the dentist' to the inbox");
        Assert.Empty(
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"));
    }

    [Theory]
    [InlineData(
        "monday meeting notes",
        "Added 'meeting notes' to the inbox, due Mon 23 Nov")]
    [InlineData(
        "every friday eat a snack",
        "Added 'eat a snack' to the inbox, due Fri 27 Nov,"
            + " every week on Friday")]
    [InlineData("plain thought", "Added 'plain thought' to the inbox")]
    public async Task Capture_SaysWhatWasReadAndWhereItWent(
        string text,
        string description)
    {
        var today = new DateOnly(2026, 11, 23);

        var result = await InCircuitAsync(
            writes => writes.CaptureAsync(
                WebWrites.NewKey(),
                CapturePhrase.Read(text, today),
                today));

        AssertWebChange(result, description, "POST", "/api/items");
    }

    // A project's page captures into the project, as a next action,
    // not into the inbox.
    [Fact]
    public async Task CaptureIntoProject_FilesANextAction_AndUndoTakesItOut()
    {
        var project = await _host.CreateAsync("/api/projects", "Kitchen");

        var result = await InCircuitAsync(
            writes => writes.CaptureIntoProjectAsync(
                WebWrites.NewKey(),
                CapturedText.Plain("Buy paint"),
                new DateOnly(2026, 11, 13),
                project));

        var change = AssertWebChange(
            result,
            "Added 'Buy paint' to Kitchen",
            "POST",
            "/api/items");
        var page = await UiPage.OpenAsync(_host, $"/projects/{project}");
        Assert.Equal(["Buy paint"], page.Texts("li.item > a"));
        Assert.Equal(["Next action"], page.Texts("section.group > h2"));
        Assert.Empty(
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"));

        await UndoAsync(change, "Added 'Buy paint' to Kitchen");
        Assert.Empty(
            (await UiPage.OpenAsync(_host, $"/projects/{project}"))
                .Texts("li.item > a"));
    }

    [Fact]
    public async Task CaptureIntoProject_ReadsDateWords()
    {
        var project = await _host.CreateAsync("/api/projects", "Kitchen");
        var today = new DateOnly(2026, 11, 13);

        var result = await InCircuitAsync(
            writes => writes.CaptureIntoProjectAsync(
                WebWrites.NewKey(),
                CapturePhrase.Read("Buy paint tomorrow", today, null),
                today,
                project));

        AssertWebChange(
            result,
            "Added 'Buy paint' to Kitchen, due Sat 14 Nov",
            "POST",
            "/api/items");
        var page = await UiPage.OpenAsync(_host, $"/projects/{project}");
        Assert.Equal(["Buy paint"], page.Texts("li.item > a"));
        Assert.Contains("due Tomorrow", page.Texts(".fact"));
    }

    // The project was deleted elsewhere while its page was open.
    [Fact]
    public async Task CaptureIntoProject_Refused_WhenTheProjectIsGone()
    {
        var result = await InCircuitAsync(
            writes => writes.CaptureIntoProjectAsync(
                WebWrites.NewKey(),
                CapturedText.Plain("Buy paint"),
                new DateOnly(2026, 11, 13),
                Guid.NewGuid()));

        Assert.NotNull(result.Error);
        Assert.Null(result.ChangeId);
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

        const string Moved = "Moved 'Call the plumber' to Waiting for · House,"
            + " deferred until Mon 16 Nov";
        var change = AssertWebChange(
            result,
            Moved,
            "PATCH",
            $"/api/items/{id}");
        var item = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
        Assert.Equal("waitingFor", item["list"]!.GetValue<string>());
        Assert.Equal(project.ToString(), item["projectId"]!.GetValue<string>());
        Assert.Equal("2026-11-16", item["deferUntil"]!.GetValue<string>());
        Assert.Empty(
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"));

        await UndoAsync(change, Moved);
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
            "Completed 'Post the parcel'",
            "POST",
            $"/api/items/{id}/complete");
        var item = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
        Assert.NotNull(item["completedAt"]);
        Assert.Empty(
            (await UiPage.OpenAsync(_host, "/next")).Texts("li.item > a"));

        await UndoAsync(change, "Completed 'Post the parcel'");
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

    // The words of a change name the item, so a refused write must
    // not reach the server log with them (see DECISIONS.md,
    // 2026-12-01): it is logged by method and path, and records
    // nothing.
    [Fact]
    public async Task RefusedEdit_LogsNoTitle_AndRecordsNothing()
    {
        var id = await _host.CreateItemAsync(
            """{"title":"Ask about the lump"}""");
        var changes = _host.Count("Changes");

        var renamed = await InCircuitAsync(
            writes => writes.EditAsync(
                WebWrites.NewKey(),
                id,
                new ItemPatch { Title = "" },
                new HashSet<string> { "title" }));
        var stale = await InCircuitAsync(
            writes => writes.CompleteAsync(
                WebWrites.NewKey(),
                id,
                new DateOnly(2026, 11, 13)));

        Assert.NotNull(renamed.Error);
        Assert.NotNull(stale.Error);
        Assert.Equal(changes, _host.Count("Changes"));
        Assert.DoesNotContain(
            _host.Logs.Entries,
            entry => entry.Message.Contains(
                    "Ask about the lump",
                    StringComparison.Ordinal)
                || (entry.Exception?.ToString() ?? "").Contains(
                    "Ask about the lump",
                    StringComparison.Ordinal));
    }

    // A new project or context is named as it was saved, without the
    // spaces it was sent with.
    [Fact]
    public async Task NewProjectAndContext_AreNamedAsSaved()
    {
        var project = await InCircuitAsync(
            writes => writes.CreateProjectAsync(
                WebWrites.NewKey(),
                "  House  ",
                null));
        AssertWebChange(
            project,
            "Created the project 'House'",
            "POST",
            "/api/projects");

        var context = await InCircuitAsync(
            writes => writes.CreateContextAsync(
                WebWrites.NewKey(),
                "\tphone "));
        AssertWebChange(
            context,
            "Created the context 'phone'",
            "POST",
            "/api/contexts");
    }

    private async Task<Guid> ProjectAsync(
        string name,
        Guid? parentId = null)
    {
        var (status, body) = await _host.ApiAsync(
            "POST",
            "/api/projects",
            System.Text.Json.JsonSerializer.Serialize(new { name, parentId }));
        Assert.Equal(HttpStatusCode.Created, status);
        return Guid.Parse(body!["data"]!["id"]!.GetValue<string>());
    }

    /// <summary>The project as the API shows it; null if it is not
    /// there (or deleted).</summary>
    private async Task<JsonNode?> ProjectJsonAsync(Guid id)
    {
        var (status, body) = await _host.ApiAsync("GET", $"/api/projects/{id}");
        return status == HttpStatusCode.NotFound ? null : body;
    }

    private static Guid? ParentOf(JsonNode project)
    {
        return project["parentId"]?.GetValue<Guid>();
    }

    // The project page's Edit dialog sends only what was changed.
    [Fact]
    public async Task EditProject_Renames_AndUndoTakesTheNameBack()
    {
        var home = await ProjectAsync("Home");
        var shed = await ProjectAsync("Fix the shed", home);

        var result = await InCircuitAsync(
            writes => writes.EditProjectAsync(
                WebWrites.NewKey(),
                shed,
                new ProjectEdit("  Mend the shed ", false, null)));

        var change = AssertWebChange(
            result,
            "Renamed the project 'Fix the shed' to 'Mend the shed'",
            "PATCH",
            $"/api/projects/{shed}");
        var edited = (await ProjectJsonAsync(shed))!;
        Assert.Equal("Mend the shed", edited["name"]!.GetValue<string>());
        Assert.Equal(home, ParentOf(edited));

        await UndoAsync(
            change,
            "Renamed the project 'Fix the shed' to 'Mend the shed'");
        Assert.Equal(
            "Fix the shed",
            (await ProjectJsonAsync(shed))!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task EditProject_Moves_UnderAnotherOrToTheTop()
    {
        var home = await ProjectAsync("Home");
        var garden = await ProjectAsync("Garden");
        var shed = await ProjectAsync("Fix the shed", home);

        var moved = await InCircuitAsync(
            writes => writes.EditProjectAsync(
                WebWrites.NewKey(),
                shed,
                new ProjectEdit(null, true, garden)));
        var change = AssertWebChange(
            moved,
            "Moved the project 'Fix the shed' into 'Garden'",
            "PATCH",
            $"/api/projects/{shed}");
        Assert.Equal(garden, ParentOf((await ProjectJsonAsync(shed))!));

        await UndoAsync(
            change,
            "Moved the project 'Fix the shed' into 'Garden'");
        Assert.Equal(home, ParentOf((await ProjectJsonAsync(shed))!));

        var both = await InCircuitAsync(
            writes => writes.EditProjectAsync(
                WebWrites.NewKey(),
                shed,
                new ProjectEdit("Shed", true, null)));
        AssertWebChange(
            both,
            "Renamed the project 'Fix the shed' to 'Shed' and moved it"
            + " to the top level",
            "PATCH",
            $"/api/projects/{shed}");
        Assert.Null(ParentOf((await ProjectJsonAsync(shed))!));
    }

    [Fact]
    public async Task EditProject_MakesItAChecklist_AndUndo()
    {
        var home = await ProjectAsync("Home");
        var groceries = await ProjectAsync("Groceries", home);

        var made = await InCircuitAsync(
            writes => writes.EditProjectAsync(
                WebWrites.NewKey(),
                groceries,
                new ProjectEdit(null, false, null, Checklist: true)));

        var change = AssertWebChange(
            made,
            "Made the project 'Groceries' a checklist",
            "PATCH",
            $"/api/projects/{groceries}");
        var edited = (await ProjectJsonAsync(groceries))!;
        Assert.True(edited["checklist"]!.GetValue<bool>());
        Assert.Equal("Groceries", edited["name"]!.GetValue<string>());
        Assert.Equal(home, ParentOf(edited));

        await UndoAsync(change, "Made the project 'Groceries' a checklist");
        Assert.False(
            (await ProjectJsonAsync(groceries))!["checklist"]!
                .GetValue<bool>());
    }

    [Fact]
    public async Task EditProject_UnderItsOwnProjectOrNameless_IsRefused()
    {
        var home = await ProjectAsync("Home");
        var shed = await ProjectAsync("Fix the shed", home);
        var changes = _host.Count("Changes");

        var loop = await InCircuitAsync(
            writes => writes.EditProjectAsync(
                WebWrites.NewKey(),
                home,
                new ProjectEdit(null, true, shed)));
        var nameless = await InCircuitAsync(
            writes => writes.EditProjectAsync(
                WebWrites.NewKey(),
                home,
                new ProjectEdit(" ", false, null)));

        Assert.Equal("A project cannot be moved under itself.", loop.Error);
        Assert.StartsWith("Name:", nameless.Error, StringComparison.Ordinal);
        Assert.Equal(changes, _host.Count("Changes"));
        Assert.Null(ParentOf((await ProjectJsonAsync(home))!));
    }

    // Everything under the project goes with it, as one change that
    // one undo brings back.
    [Fact]
    public async Task DeleteProject_TakesWhatIsUnderIt_AndUndoBringsItBack()
    {
        var home = await ProjectAsync("Home");
        var shed = await ProjectAsync("Fix the shed", home);
        var roof = await _host.CreateItemAsync(
            $$"""{"title":"Patch the roof","projectId":"{{shed}}"}""");
        var gutters = await _host.CreateItemAsync(
            $$"""{"title":"Clear the gutters","projectId":"{{home}}"}""");

        var result = await InCircuitAsync(
            writes => writes.DeleteProjectAsync(WebWrites.NewKey(), home));

        var change = AssertWebChange(
            result,
            "Deleted the project 'Home'",
            "DELETE",
            $"/api/projects/{home}");
        Assert.Null(await ProjectJsonAsync(home));
        Assert.Null(await ProjectJsonAsync(shed));
        Assert.Null(await _host.ItemJsonAsync(roof));
        Assert.Null(await _host.ItemJsonAsync(gutters));

        await UndoAsync(change, "Deleted the project 'Home'");
        Assert.Equal(home, ParentOf((await ProjectJsonAsync(shed))!));
        Assert.NotNull(await _host.ItemJsonAsync(roof));
        Assert.NotNull(await _host.ItemJsonAsync(gutters));
    }

    [Fact]
    public async Task DeleteProject_ThatIsGone_IsRefused()
    {
        var home = await ProjectAsync("Home");
        await _host.ApiAsync("DELETE", $"/api/projects/{home}");
        var changes = _host.Count("Changes");

        var result = await InCircuitAsync(
            writes => writes.DeleteProjectAsync(WebWrites.NewKey(), home));

        Assert.NotNull(result.Error);
        Assert.Null(result.ChangeId);
        Assert.Equal(changes, _host.Count("Changes"));
    }

    // An undo is named by what it took back, and taking the undo back
    // is a redo, not an undo of an undo.
    [Fact]
    public async Task UndoAndRedo_AreNamedByWhatTheyTookBack()
    {
        var id = await _host.CreateItemAsync(
            """{"title":"Post the parcel","list":"nextAction"}""");
        var done = await InCircuitAsync(
            writes => writes.CompleteAsync(WebWrites.NewKey(), id, null));
        const string Completed = "Completed 'Post the parcel'";
        AssertWebChange(
            done,
            Completed,
            "POST",
            $"/api/items/{id}/complete");

        await UndoAsync(done.ChangeId!.Value, Completed);
        var undo = _host.LastChange()!.Value.Id;
        var redo = await InCircuitAsync(
            writes => writes.UndoAsync(WebWrites.NewKey(), undo));

        AssertWebChange(
            redo,
            "Redid: " + Completed,
            "POST",
            $"/api/changes/{undo}/undo");
        var item = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
        Assert.NotNull(item["completedAt"]);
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

        AssertWebChange(
            first,
            "Completed 'Water the ferns'; next on Fri 20 Nov",
            "POST",
            $"/api/items/{id}/complete");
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
