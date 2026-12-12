using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.Extensions.DependencyInjection;
using Nudge.Web.Api;
using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The writes of the web UI, sent as the browser sends its forms:
/// each is recorded as made by <c>web</c>, under the API's own
/// description, and its undo, from the notice shown after it, puts
/// the item back as it was. A form sent twice is carried out once,
/// one without the antiforgery token is refused, and a refusal is
/// shown on the page. The item page is edited in place: its writes
/// are made as its circuit makes them (see ItemInPlace), from the
/// fields it was sent with, and taken back as its Undo bar does.
/// </summary>
public sealed class UiOperationTests : IAsyncLifetime
{
    /// <summary>Midday in New York on Friday 13 November 2026.
    /// </summary>
    private static readonly DateTimeOffset Now =
        new(2026, 11, 13, 17, 0, 0, TimeSpan.Zero);

    private readonly WebUiHost _host = new(now: Now);

    private readonly ItemInPlace _inPlace;

    public UiOperationTests()
    {
        _inPlace = new ItemInPlace(_host);
    }

    public async Task InitializeAsync()
    {
        await _host.SignInAsync();
    }

    public Task DisposeAsync()
    {
        _host.Dispose();
        return Task.CompletedTask;
    }

    private Task<Guid> InboxItemAsync(string title = "Call the plumber")
    {
        return _host.CreateItemAsync($$"""{"title":"{{title}}"}""");
    }

    /// <summary>The forms on the inbox and next actions update in
    /// place and post nothing (see InPlaceWriteTests); a list whose
    /// rows still post their forms is waiting for.</summary>
    private Task<Guid> WaitingItemAsync(string title = "Hear back from Sam")
    {
        return _host.CreateItemAsync(
            $$"""{"title":"{{title}}","list":"waitingFor"}""");
    }

    /// <summary>The capture form on every page but the inbox.
    /// </summary>
    private const string Capture = Nudge.Web.Components.Shared.QuickAdd.FormName;

    /// <summary>A static page with the capture form.</summary>
    private const string CapturePage = "/waiting";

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

    private static string PathOf(HttpResponseMessage reply)
    {
        return new Uri(new Uri("https://localhost"), reply.Headers.Location!)
            .PathAndQuery;
    }

    /// <summary>Checks that the answer went back with the change,
    /// and that the change is the newest, made by the web UI.
    /// </summary>
    private long AssertWebChange(
        HttpResponseMessage reply,
        string description)
    {
        Assert.True(
            reply.StatusCode == HttpStatusCode.Redirect,
            $"{(int)reply.StatusCode}");
        var location = new Uri(
            new Uri("https://localhost"),
            reply.Headers.Location!);
        var id = long.Parse(WebUiHost.Query(location)["change"]);
        var last = _host.LastChange()!.Value;
        Assert.Equal(id, last.Id);
        Assert.Equal("web", last.Source);
        Assert.Equal(description, last.Description);
        AssertLikeTheApi();
        return id;
    }

    /// <summary>Checks that a write made in place was carried out,
    /// and that its change is the newest, made by the web UI.
    /// </summary>
    private long AssertWebChange(
        WebWriteResult result,
        string description)
    {
        Assert.True(result.Error is null, result.Error);
        var id = result.ChangeId!.Value;
        var last = _host.LastChange()!.Value;
        Assert.Equal(id, last.Id);
        Assert.Equal("web", last.Source);
        Assert.Equal(description, last.Description);
        AssertLikeTheApi();
        return id;
    }

    /// <summary>Undoes a change made in place with the Undo bar's
    /// write, after checking the bar would show it as done, and checks
    /// the undo is the web UI's too.</summary>
    private async Task UndoInPlaceAsync(
        long changeId,
        string description)
    {
        var shown = await _inPlace.ShownAsync(changeId);
        Assert.NotNull(shown);
        Assert.Null(shown.Undoes);
        Assert.Equal(description, shown.Description);

        AssertWebChange(
            await _inPlace.UndoAsync(changeId),
            "Undid: " + description);
    }

    /// <summary>
    /// The newest web write was kept under the method and path of
    /// exactly one API write endpoint, so the web UI's literals cannot
    /// drift from the API's definitions. Its description is the web
    /// UI's own, in plain words (see ChangeWords); the endpoint's is
    /// returned, for a write whose words are still the API's.
    /// </summary>
    private string AssertLikeTheApi()
    {
        var (method, path) = _host.LastRecord()!.Value;
        var matches = _host.Services
            .GetRequiredService<EndpointDataSource>()
            .Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<WriteEndpoint>() is not null)
            .Where(
                e => e.Metadata
                    .GetMetadata<HttpMethodMetadata>()!
                    .HttpMethods
                    .Contains(method))
            .Where(
                e => new TemplateMatcher(
                        TemplateParser.Parse(
                            Regex.Replace(
                                e.RoutePattern.RawText!,
                                ":[a-z]+}",
                                "}")),
                        new RouteValueDictionary())
                    .TryMatch(path, new RouteValueDictionary()))
            .ToList();
        return Assert.Single(matches)
            .Metadata
            .GetMetadata<WriteEndpoint>()!
            .Description;
    }

    /// <summary>Undoes a change with the notice on the page the
    /// write went back to, and checks the undo is the web UI's too.
    /// </summary>
    private async Task UndoFromNoticeAsync(
        HttpResponseMessage reply,
        string description)
    {
        var page = await UiPage.OpenAsync(_host, PathOf(reply));
        Assert.Contains(description + ".", page.Texts(".notice span"));

        AssertWebChange(
            await page.SubmitAsync("undo-notice"),
            "Undid: " + description);
    }

    /// <summary>Does a write from the item's page, in place, checks
    /// it, undoes it, and checks the item is as it was.</summary>
    private async Task<JsonNode> WriteAndUndoAsync(
        Guid id,
        string section,
        string description,
        params (string Name, string? Value)[] fields)
    {
        var before = await _host.ItemJsonAsync(id);
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        var result = await _inPlace.SubmitAsync(page, section, fields);

        var change = AssertWebChange(result, description);
        var after = await _host.ItemJsonAsync(id);
        Assert.NotEqual(before, after);
        await UndoInPlaceAsync(change, description);
        Assert.Equal(before, await _host.ItemJsonAsync(id));
        return JsonNode.Parse(after ?? "null")!;
    }

    [Fact]
    public async Task Capture_PutsTheItemInTheInbox_AndUndoTakesItOut()
    {
        var page = await UiPage.OpenAsync(_host, CapturePage);

        var reply = await page.SubmitAsync(
            Capture,
            ("title", "  Book the dentist  "));

        AssertWebChange(reply, "Create item");
        // A capture without date words keeps the API's words, until
        // it gets words of its own.
        Assert.Equal(ChangeWords.Captured, AssertLikeTheApi());
        var after = await UiPage.OpenAsync(_host, "/inbox");
        Assert.Contains("Book the dentist", after.Texts("li.item > a"));

        await UndoFromNoticeAsync(reply, "Create item");
        Assert.DoesNotContain(
            "Book the dentist",
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"));
    }

    // Processing from the inbox updates in place and posts no form:
    // Process_MovesTheItemOutOfTheInbox_AndUndoBringsItBack is in
    // InPlaceWriteTests.

    [Fact]
    public async Task Complete_FromAList_FinishesTheItem_AndUndoReopensIt()
    {
        var id = await WaitingItemAsync();
        var before = await _host.ItemJsonAsync(id);
        var list = await UiPage.OpenAsync(_host, "/waiting");

        var reply = await list.SubmitAsync($"complete-{id:N}");

        AssertWebChange(reply, "Completed 'Hear back from Sam'");
        var item = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
        Assert.NotNull(item["completedAt"]);
        Assert.Empty(
            (await UiPage.OpenAsync(_host, "/waiting")).Texts("li.item > a"));

        await UndoFromNoticeAsync(reply, "Completed 'Hear back from Sam'");
        Assert.Equal(before, await _host.ItemJsonAsync(id));
    }

    [Fact]
    public async Task Defer_SetsTheDate_AndUndoTakesItBack()
    {
        var id = await InboxItemAsync();

        var after = await WriteAndUndoAsync(
            id,
            "defer",
            "Deferred 'Call the plumber' until Tue 1 Dec",
            ("deferUntil", "2026-12-01"));

        Assert.Equal("2026-12-01", after["deferUntil"]!.GetValue<string>());
    }

    [Fact]
    public async Task Deadline_SetsTheDate_AndUndoTakesItBack()
    {
        var id = await InboxItemAsync();

        var after = await WriteAndUndoAsync(
            id,
            "deadline",
            "Set the deadline of 'Call the plumber' to Tue 1 Dec",
            ("deadline", "2026-12-01"));

        Assert.Equal("2026-12-01", after["deadline"]!.GetValue<string>());
        Assert.Null(after["due"]);
    }

    [Theory]
    [InlineData("90", 90)]
    [InlineData("1h 30m", 90)]
    [InlineData("1.5h", 90)]
    [InlineData("1h30m", 90)]
    [InlineData("90 min", 90)]
    public async Task Duration_IsTyped_AndUndoTakesItBack(
        string typed,
        int minutes)
    {
        var id = await InboxItemAsync();

        var after = await WriteAndUndoAsync(
            id,
            "duration",
            "Set the duration of 'Call the plumber' to 1h 30m",
            ("duration", typed));

        Assert.Equal(minutes, after["duration"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("4.1h")]
    [InlineData("4.1 hours")]
    [InlineData("4h 6m")]
    public async Task Duration_InDecimalHours_IsExact(string typed)
    {
        // 60 * 4.1 is 245.99999999999997 in binary floating point.
        var id = await InboxItemAsync();

        var after = await WriteAndUndoAsync(
            id,
            "duration",
            "Set the duration of 'Call the plumber' to 4h 6m",
            ("duration", typed));

        Assert.Equal(246, after["duration"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("soon")]
    [InlineData("0")]
    [InlineData("10081")]
    [InlineData("8 days")]
    [InlineData("1.25m")]
    [InlineData("0.01h")]
    [InlineData("\uFF14\uFF15")]
    public async Task Refusal_ForABadDuration_ChangesNothing(string typed)
    {
        var id = await InboxItemAsync();
        var changes = _host.Count("Changes");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        var result = await _inPlace.SubmitAsync(
            page,
            "duration",
            ("duration", typed));

        Assert.Contains("1h 30m", result.Error);
        Assert.Null(result.ChangeId);
        Assert.Equal(changes, _host.Count("Changes"));
    }

    [Fact]
    public async Task EditRecurrence_SetsTheRule_AndUndoTakesItBack()
    {
        var id = await _host.CreateItemAsync(
            """{"title":"Pay rent","due":{"date":"2026-11-30"}}""");

        var after = await WriteAndUndoAsync(
            id,
            "repeat",
            "Set 'Pay rent' to repeat every month on the last day,"
            + " on a fixed schedule; next on Mon 30 Nov",
            ("preset", RepeatPresets.Custom),
            ("rule", "FREQ=MONTHLY;BYMONTHDAY=-1"),
            ("mode", "FixedSchedule"));

        Assert.Equal(
            "FREQ=MONTHLY;BYMONTHDAY=-1",
            after["repeat"]!["rule"]!.GetValue<string>());
    }

    [Fact]
    public async Task EditRecurrence_OfARepeatingItem_KeepsItsDueDate()
    {
        var id = await WeeklyAsync();

        var after = await WriteAndUndoAsync(
            id,
            "repeat",
            "Set 'Water the ferns' to repeat every 2 weeks on Friday,"
            + " on a fixed schedule; next on Fri 13 Nov",
            ("preset", RepeatPresets.Custom),
            ("rule", "FREQ=WEEKLY;INTERVAL=2;BYDAY=FR"));

        Assert.Equal(
            "FREQ=WEEKLY;INTERVAL=2;BYDAY=FR",
            after["repeat"]!["rule"]!.GetValue<string>());
        Assert.Equal(
            "2026-11-13",
            after["due"]!["date"]!.GetValue<string>());
    }

    [Fact]
    public async Task StopRepeating_KeepsTheDueDate_AndUndoBringsTheRuleBack()
    {
        var id = await WeeklyAsync();

        var after = await WriteAndUndoAsync(
            id,
            "stop-repeating",
            "Stopped repeating 'Water the ferns'");

        Assert.Null(after["repeat"]);
        Assert.Equal("2026-11-13", after["due"]!["date"]!.GetValue<string>());
    }

    [Fact]
    public async Task Reschedule_AndClearTheDueDate_CanEachBeUndone()
    {
        var id = await InboxItemAsync();
        await WriteAndUndoAsync(
            id,
            "due",
            "Changed the due date of 'Call the plumber' to Fri 20 Nov",
            ("date", "2026-11-20"));

        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        AssertWebChange(
            await _inPlace.SubmitAsync(page, "due", ("date", "2026-11-20")),
            "Changed the due date of 'Call the plumber' to Fri 20 Nov");
        await WriteAndUndoAsync(
            id,
            "due",
            "Changed the due time of 'Call the plumber' to 14:30",
            ("time", "14:30"));
        await WriteAndUndoAsync(
            id,
            "clear-due",
            "Cleared the due date of 'Call the plumber'");
    }

    // Each field saves on its own, as its own change, with its own
    // undo; taken back in turn, the item is as it was.
    [Fact]
    public async Task Edit_ChangesTheFields_AndUndoTakesThemBack()
    {
        var id = await InboxItemAsync();
        var before = await _host.ItemJsonAsync(id);
        var changes = new List<(long Id, string Description)>();
        const string Renamed = "'Call the plumber about the tap'";

        foreach (var (section, field, value, description) in new[]
        {
            (
                "title",
                "title",
                "Call the plumber about the tap",
                $"Renamed 'Call the plumber' to {Renamed}"),
            (
                "notes",
                "notes",
                "After nine.",
                $"Changed the notes of {Renamed}"),
            (
                "list",
                "list",
                "NextAction",
                $"Moved {Renamed} to Next actions"),
            (
                "priority",
                "priority",
                "High",
                $"Set {Renamed} to high priority"),
            (
                "do-not-auto-reschedule",
                "doNotAutoReschedule",
                "true",
                $"Set {Renamed} not to reschedule on its own"),
        })
        {
            var page = await UiPage.OpenAsync(_host, $"/items/{id}");
            var result = await _inPlace.SubmitAsync(
                page,
                section,
                (field, value));
            changes.Add((AssertWebChange(result, description), description));
        }

        var written = await _host.ItemJsonAsync(id);
        Assert.NotEqual(before, written);
        var after = JsonNode.Parse(written!)!;
        changes.Reverse();
        foreach (var (change, description) in changes)
        {
            await UndoInPlaceAsync(change, description);
        }

        Assert.Equal(before, await _host.ItemJsonAsync(id));
        Assert.Equal(
            "Call the plumber about the tap",
            after["title"]!.GetValue<string>());
        Assert.Equal("high", after["priority"]!.GetValue<string>());
        Assert.True(after["doNotAutoReschedule"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ContextsAndReminders_CanBeAddedAndRemoved()
    {
        var id = await InboxItemAsync();
        await _host.CreateAsync("/api/contexts", "phone");
        await _host.ApiAsync(
            "PUT",
            $"/api/items/{id}/due",
            """{"date":"2026-11-20"}""");

        var withContext = await WriteAndUndoAsync(
            id,
            "add-context",
            "Added the context phone to 'Call the plumber'");
        Assert.Single(withContext["contextIds"]!.AsArray());
        var withReminder = await WriteAndUndoAsync(
            id,
            "add-reminder",
            "Added a reminder to 'Call the plumber', 23:30 the day before",
            ("reminder", ReminderPresets.Custom),
            ("offsetMinutes", "-30"));
        Assert.Equal(
            -30,
            withReminder["reminders"]![0]!["offsetMinutes"]!.GetValue<int>());

        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        AssertWebChange(
            await _inPlace.SubmitAsync(page, "add-context"),
            "Added the context phone to 'Call the plumber'");
        var context = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!
            ["contextIds"]![0]!.GetValue<string>();
        await WriteAndUndoAsync(
            id,
            $"remove-context-{Guid.Parse(context):N}",
            "Removed the context phone from 'Call the plumber'");
    }

    [Fact]
    public async Task Delete_TakesTheItemAway_AndUndoBringsItBack()
    {
        var id = await InboxItemAsync();
        var before = await _host.ItemJsonAsync(id);
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        var reply = await page.SubmitAsync("delete");

        AssertWebChange(reply, "Deleted 'Call the plumber'");
        Assert.StartsWith("/inbox?change=", PathOf(reply), StringComparison.Ordinal);
        Assert.Null(await _host.ItemJsonAsync(id));
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await _host.GetAsync($"/items/{id}")).StatusCode);

        await UndoFromNoticeAsync(reply, "Deleted 'Call the plumber'");
        Assert.Equal(before, await _host.ItemJsonAsync(id));
    }

    [Fact]
    public async Task Undo_FromTheChangesPage_TakesAnApiChangeBack()
    {
        var id = await InboxItemAsync();
        var before = await _host.ItemJsonAsync(id);
        await _host.ApiAsync(
            "PATCH",
            $"/api/items/{id}",
            """{"title":"Renamed by the agent"}""");
        var made = _host.LastChange()!.Value;
        Assert.StartsWith("api:", made.Source, StringComparison.Ordinal);
        var changes = await UiPage.OpenAsync(_host, "/changes");

        var reply = await changes.SubmitAsync($"undo-{made.Id}");

        AssertWebChange(reply, "Undid: Edit item");
        Assert.Equal(before, await _host.ItemJsonAsync(id));
    }

    // The same form sent twice, as a double click or a resend would,
    // is carried out once and answered the same.
    [Fact]
    public async Task SameFormSentTwice_IsCarriedOutOnce()
    {
        var page = await UiPage.OpenAsync(_host, CapturePage);
        var fields = page.Fields(Capture);
        fields["title"] = "Buy stamps";
        var changes = _host.Count("Changes");

        var first = await page.SendAsync(fields);
        var second = await page.SendAsync(fields);

        Assert.Equal(changes + 1, _host.Count("Changes"));
        Assert.Equal(PathOf(first), PathOf(second));
        Assert.Single(
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"),
            "Buy stamps");
    }

    // Processing, which also took its form away, is in place now and
    // posts no form.
    public static IEnumerable<object[]> FormsThatGoAway =>
        new[] { "complete", "delete" }
            .Select(form => new object[] { form });

    /// <summary>The page and form for a write after which the form
    /// is no longer shown.</summary>
    private async Task<(UiPage Page, string Form)> FormThatGoesAwayAsync(
        string kind)
    {
        var id = await WaitingItemAsync();
        return kind switch
        {
            "complete" => (await UiPage.OpenAsync(_host, "/waiting"), $"complete-{id:N}"),
            _ => (await UiPage.OpenAsync(_host, $"/items/{id}"), "delete"),
        };
    }

    // The first write takes the form off the page (the item leaves
    // the inbox, or is gone); sending it again is still answered as
    // the first time, with the same change to undo.
    [Theory]
    [MemberData(nameof(FormsThatGoAway))]
    public async Task SameFormSentTwice_AfterItsFormIsGone_IsAnsweredTheSame(
        string kind)
    {
        var (page, form) = await FormThatGoesAwayAsync(kind);
        var fields = page.Fields(form);

        var first = await page.SendAsync(fields);
        var changes = _host.Count("Changes");
        var again = await page.SendAsync(fields);

        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        Assert.Equal(PathOf(first), PathOf(again));
        Assert.Equal(changes, _host.Count("Changes"));
        var notice = await UiPage.OpenAsync(_host, PathOf(again));
        Assert.True(notice.HasForm("undo-notice"));
    }

    // A key that was never used gets no answer it has not earned.
    [Theory]
    [MemberData(nameof(FormsThatGoAway))]
    public async Task NewKey_ForAFormThatIsGone_IsRefused(string kind)
    {
        var (page, form) = await FormThatGoesAwayAsync(kind);
        var fields = page.Fields(form);
        await page.SendAsync(fields);
        var changes = _host.Count("Changes");

        var reply = await page.SendAsync(
            fields,
            ("key", Guid.NewGuid().ToString("N")));

        Assert.NotEqual(HttpStatusCode.Redirect, reply.StatusCode);
        Assert.Equal(changes, _host.Count("Changes"));
    }

    // A replay needs the antiforgery token like any form.
    [Fact]
    public async Task SameFormSentTwice_WithoutTheToken_IsRefused()
    {
        var (page, form) = await FormThatGoesAwayAsync("complete");
        var fields = page.Fields(form);
        await page.SendAsync(fields);

        var reply = await page.SendAsync(
            fields,
            ("__RequestVerificationToken", null));

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
    }

    // A replay needs the owner signed in like any form: without the
    // cookie it is sent to sign-in, and nothing is written.
    [Fact]
    public async Task SameFormSentTwice_WithoutTheCookie_SendsToSignIn()
    {
        var (page, form) = await FormThatGoesAwayAsync("complete");
        var fields = page.Fields(form);
        await page.SendAsync(fields);
        var changes = _host.Count("Changes");

        var reply = await _host.SendAsync(
            HttpMethod.Post,
            page.Path,
            new FormUrlEncodedContent(fields),
            withCookies: false);

        Assert.Equal(HttpStatusCode.Redirect, reply.StatusCode);
        Assert.StartsWith(
            "https://localhost/signin?returnUrl=",
            reply.Headers.Location!.ToString(),
            StringComparison.Ordinal);
        Assert.Equal(changes, _host.Count("Changes"));
    }

    // A key the API stored under a name like the web UI's is not the
    // UI's to replay: its fingerprint is the API request's, so the
    // form goes on to the page, which refuses the key.
    [Fact]
    public async Task KeyStoredByTheApi_IsNotReplayedThroughTheUi()
    {
        var hex = Guid.NewGuid().ToString("N");
        var token = await _host.CreateTokenAsync("agent");
        using var message = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/contexts")
        {
            Content = new StringContent(
                """{"name":"phone"}""",
                System.Text.Encoding.UTF8,
                "application/json"),
        };
        message.Headers.Add("Authorization", $"Bearer {token}");
        message.Headers.Add("Idempotency-Key", $"web-{hex}");
        var api = await _host.Client.SendAsync(message);
        Assert.Equal(HttpStatusCode.Created, api.StatusCode);
        var changes = _host.Count("Changes");
        var form = await UiPage.OpenAsync(_host, CapturePage);

        var reply = await form.SubmitAsync(
            Capture,
            ("title", "Buy stamps"),
            ("key", hex));

        var page = await UiPage.FromAsync(_host, CapturePage, reply);
        Assert.Contains(
            page.Texts("[role=alert]"),
            text => text.Contains("already sent", StringComparison.Ordinal));
        Assert.Equal(changes, _host.Count("Changes"));
        Assert.Equal(0, _host.Count("Items"));
    }

    // Where to go after a write comes from the form, so a changed one
    // is never followed off the site; a replay with it is no replay.
    [Fact]
    public async Task Replay_WithAnotherTarget_IsNotFollowed()
    {
        var (page, form) = await FormThatGoesAwayAsync("complete");
        var fields = page.Fields(form);
        await page.SendAsync(fields);

        var reply = await page.SendAsync(
            fields,
            ("then", "//evil.example.test/inbox"));

        Assert.NotEqual(HttpStatusCode.Redirect, reply.StatusCode);
    }

    [Theory]
    [InlineData("/inbox", 5L, "/inbox?change=5")]
    [InlineData("/items/a?change=3", 4L, "/items/a?change=4")]
    [InlineData("//evil.example.test/inbox", 5L, "/?change=5")]
    [InlineData("/\\evil.example.test", null, "/")]
    [InlineData("/inbox\\..", null, "/")]
    [InlineData("/in\u0001box", null, "/")]
    [InlineData("https://evil.example.test/", null, "/")]
    [InlineData(null, null, "/")]
    public void Target_IsAlwaysOnThisSite(
        string? then,
        long? changeId,
        string expected)
    {
        Assert.Equal(expected, WebWrites.Target(then, changeId));
    }

    // The indent of a project in the tree is CSS, which takes a
    // point, whatever the culture.
    [Fact]
    public async Task ProjectTree_IndentIsWrittenWithAPoint()
    {
        var house = await _host.CreateAsync("/api/projects", "House");
        await _host.ApiAsync(
            "POST",
            "/api/projects",
            $$"""{"name":"Kitchen","parentId":"{{house}}"}""");
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var page = await UiPage.OpenAsync(_host, "/projects");

            Assert.Contains("margin-left: 1.5rem", page.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("1,5rem", page.Html, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public async Task SameKey_WithOtherValues_IsRefusedOnThePage()
    {
        var form = await UiPage.OpenAsync(_host, CapturePage);
        var fields = form.Fields(Capture);
        await form.SendAsync(fields, ("title", "Buy stamps"));
        var changes = _host.Count("Changes");

        var reply = await form.SendAsync(fields, ("title", "Buy envelopes"));

        var page = await UiPage.FromAsync(_host, CapturePage, reply);
        Assert.Contains(
            page.Texts(".error"),
            text => text.Contains("already sent", StringComparison.Ordinal));
        Assert.Equal(changes, _host.Count("Changes"));
    }

    [Fact]
    public async Task Form_WithoutTheAntiforgeryToken_IsRefused()
    {
        var page = await UiPage.OpenAsync(_host, CapturePage);
        var changes = _host.Count("Changes");

        var reply = await page.SubmitAsync(
            Capture,
            ("title", "Buy stamps"),
            ("__RequestVerificationToken", null));

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        Assert.Equal(changes, _host.Count("Changes"));
        Assert.Equal(0, _host.Count("Items"));
    }

    [Fact]
    public async Task Form_WithAnotherSessionsToken_IsRefused()
    {
        // Two sessions of the owner on the same app, so the token can
        // be read; it is refused for not belonging to this session's
        // antiforgery cookie.
        var page = await UiPage.OpenAsync(_host, CapturePage);
        var fields = page.Fields(Capture);
        var first = new Dictionary<string, string>(_host.Cookies);
        _host.Cookies.Clear();
        await _host.SignInAsync();
        var token = (await UiPage.OpenAsync(_host, CapturePage))
            .Fields(Capture)["__RequestVerificationToken"];
        Assert.NotEqual(fields["__RequestVerificationToken"], token);
        _host.Cookies.Clear();
        foreach (var (name, value) in first)
        {
            _host.Cookies[name] = value;
        }

        var reply = await page.SendAsync(
            fields,
            ("title", "Buy stamps"),
            ("__RequestVerificationToken", token));

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        Assert.Equal(0, _host.Count("Items"));
    }

    [Fact]
    public async Task Refusal_IsShownOnThePage_AndNothingIsWritten()
    {
        var form = await UiPage.OpenAsync(_host, CapturePage);
        var changes = _host.Count("Changes");

        var reply = await form.SubmitAsync(Capture, ("title", "   "));

        Assert.StartsWith(
            "text/html",
            reply.Content.Headers.ContentType!.ToString(),
            StringComparison.Ordinal);
        var page = await UiPage.FromAsync(_host, CapturePage, reply);
        var error = Assert.Single(page.Texts("[role=alert]"));
        Assert.StartsWith("Title:", error, StringComparison.Ordinal);
        Assert.Equal(changes, _host.Count("Changes"));
    }

    // The refusal shown under its field on the page:
    // ItemDetailsTests.BadDate_IsRefusedUnderItsField.
    [Fact]
    public async Task Refusal_ForABadDate_IsShownOnThePage()
    {
        var id = await InboxItemAsync();
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        var result = await _inPlace.SubmitAsync(
            page,
            "defer",
            ("deferUntil", "soon"));

        Assert.False(string.IsNullOrEmpty(result.Error));
        Assert.Null(result.ChangeId);
    }

    // Processing keeps the project and defer date an item has:
    // Process_KeepsTheProjectAndDeferDateItHas is a browser test now
    // (InPlaceTests), as the inbox updates in place.

    // A due time with seconds, as the API can set it, survives a
    // reschedule of the date from the item's page.
    [Fact]
    public async Task Reschedule_KeepsTheSecondsOfTheDueTime()
    {
        var id = await _host.CreateItemAsync(
            """{"title":"Call at the half","due":{"date":"2026-11-20","time":"09:30:45"}}""");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        Assert.Equal("09:30:45", page.Section("due")["time"]);

        AssertWebChange(
            await _inPlace.SubmitAsync(page, "due", ("date", "2026-11-21")),
            "Changed the due date of 'Call at the half' to Sat 21 Nov 09:30");

        var due = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!["due"]!;
        Assert.Equal("2026-11-21", due["date"]!.GetValue<string>());
        Assert.Equal("09:30:45", due["time"]!.GetValue<string>());
    }

    // A time the owner did not touch is not changed by the form, even
    // with a fraction of a second the form cannot show.
    [Fact]
    public async Task Reschedule_OfTheDateOnly_LeavesAnyDueTimeAsItWas()
    {
        var id = await _host.CreateItemAsync(
            """{"title":"Call on the dot","due":{"date":"2026-11-20","time":"09:30:45.123"}}""");
        var before = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!
            ["due"]!["time"]!.GetValue<string>();
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        AssertWebChange(
            await _inPlace.SubmitAsync(page, "due", ("date", "2026-11-21")),
            "Changed the due date of 'Call on the dot' to Sat 21 Nov 09:30");

        var due = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!["due"]!;
        Assert.Equal("2026-11-21", due["date"]!.GetValue<string>());
        Assert.Equal(before, due["time"]!.GetValue<string>());
        Assert.StartsWith("09:30:45.123", before, StringComparison.Ordinal);
    }

    // A time the owner does change is taken as typed.
    [Fact]
    public async Task Reschedule_WithANewTime_TakesIt()
    {
        var id = await _host.CreateItemAsync(
            """{"title":"Call on the dot","due":{"date":"2026-11-20","time":"09:30:45.123"}}""");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        AssertWebChange(
            await _inPlace.SubmitAsync(page, "due", ("time", "10:15")),
            "Changed the due time of 'Call on the dot' to 10:15");

        var due = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!["due"]!;
        Assert.Equal("10:15:00", due["time"]!.GetValue<string>());
    }

    // A page left open edits only the field changed on it: the notes
    // changed elsewhere since it was opened are not put back.
    [Fact]
    public async Task StalePage_EditingTheTitle_KeepsNotesChangedElsewhere()
    {
        var id = await InboxItemAsync();
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        await _host.ApiAsync(
            "PATCH",
            $"/api/items/{id}",
            """{"notes":"Changed elsewhere."}""");

        AssertWebChange(
            await _inPlace.SubmitAsync(
                page,
                "title",
                ("title", "Call the plumber today")),
            "Renamed 'Call the plumber' to 'Call the plumber today'");

        var item = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
        Assert.Equal("Call the plumber today", item["title"]!.GetValue<string>());
        Assert.Equal("Changed elsewhere.", item["notes"]!.GetValue<string>());
    }

    // A page left open that changes only the due time keeps the due
    // date changed elsewhere since it was opened.
    [Fact]
    public async Task StalePage_ChangingOnlyTheTime_KeepsADueDateChangedElsewhere()
    {
        var id = await _host.CreateItemAsync(
            """{"title":"Call the builder","due":{"date":"2026-11-20","time":"09:00"}}""");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        await _host.ApiAsync(
            "PUT",
            $"/api/items/{id}/due",
            """{"date":"2026-11-23","time":"09:00"}""");

        AssertWebChange(
            await _inPlace.SubmitAsync(page, "due", ("time", "10:30")),
            "Changed the due time of 'Call the builder' to 10:30");

        var due = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!["due"]!;
        Assert.Equal("2026-11-23", due["date"]!.GetValue<string>());
        Assert.Equal("10:30:00", due["time"]!.GetValue<string>());
    }

    // A page opened with no due date, on which only a time is then
    // set, keeps a due date set elsewhere since: only emptying the
    // date clears it.
    [Fact]
    public async Task StalePage_SettingOnlyATime_KeepsADueDateSetElsewhere()
    {
        var id = await InboxItemAsync();
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        await _host.ApiAsync(
            "PUT",
            $"/api/items/{id}/due",
            """{"date":"2026-11-23"}""");

        AssertWebChange(
            await _inPlace.SubmitAsync(page, "due", ("time", "10:30")),
            "Changed the due time of 'Call the plumber' to 10:30");

        var due = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!["due"]!;
        Assert.Equal("2026-11-23", due["date"]!.GetValue<string>());
        Assert.Equal("10:30:00", due["time"]!.GetValue<string>());
    }

    [Fact]
    public async Task TimeEdit_DoesNotRestoreAClearedDate()
    {
        var id = await _host.CreateItemAsync(
            """{"title":"Call the builder","due":{"date":"2026-11-20","time":"09:00"}}""");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        await _host.ApiAsync("DELETE", $"/api/items/{id}/due");
        var changes = _host.Count("Changes");

        var refused = await _inPlace.SubmitAsync(page, "due", ("time", "10:30"));

        Assert.Contains("A time needs a date", refused.Error, StringComparison.Ordinal);
        Assert.Equal(changes, _host.Count("Changes"));
        Assert.Null(JsonNode.Parse((await _host.ItemJsonAsync(id))!)!["due"]);
    }

    [Fact]
    public async Task TimeEdit_WithTheDisplayedTime_ReplacesFractionalSeconds()
    {
        var id = await _host.CreateItemAsync(
            """{"title":"Call the builder","due":{"date":"2026-11-20","time":"09:30:45.123"}}""");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        Assert.Equal("09:30:45", page.Section("due")["time"]);

        AssertWebChange(
            await _inPlace.SubmitAsync(page, "due", ("time", "09:30:45")),
            "Changed the due time of 'Call the builder' to 09:30");

        var due = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!["due"]!;
        Assert.Equal("09:30:45", due["time"]!.GetValue<string>());
    }

    // An empty title is refused, under the field, and the item keeps
    // the title it has.
    [Fact]
    public async Task EmptyTitle_IsRefused_AndTheTitleIsKept()
    {
        var id = await InboxItemAsync();
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        var changes = _host.Count("Changes");

        var result = await _inPlace.SubmitAsync(page, "title", ("title", "   "));

        Assert.Equal("Give the item a title.", result.Error);
        Assert.Equal(changes, _host.Count("Changes"));
        var item = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
        Assert.Equal("Call the plumber", item["title"]!.GetValue<string>());
    }

    // A due time needs a due date; emptying the date clears the due
    // date, time and all.
    [Fact]
    public async Task DueTime_NeedsADate_AndAnEmptyDateClearsIt()
    {
        var id = await InboxItemAsync();
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        var changes = _host.Count("Changes");

        var refused = await _inPlace.SubmitAsync(page, "due", ("time", "09:00"));

        Assert.Contains("A time needs a date", refused.Error, StringComparison.Ordinal);
        Assert.Equal(changes, _host.Count("Changes"));

        await _host.ApiAsync(
            "PUT",
            $"/api/items/{id}/due",
            """{"date":"2026-11-20","time":"09:00"}""");
        page = await UiPage.OpenAsync(_host, $"/items/{id}");
        AssertWebChange(
            await _inPlace.SubmitAsync(page, "due", ("date", "")),
            "Cleared the due date of 'Call the plumber'");
        Assert.Null(JsonNode.Parse((await _host.ItemJsonAsync(id))!)!["due"]);
    }

    // A reminder's minutes count from the due time, or from midnight
    // when there is none, and the page says so.
    [Fact]
    public async Task ReminderMinutes_AreDescribedFromTheDueTime()
    {
        var id = await _host.CreateItemAsync(
            """
            {"title":"Meet the builder",
             "due":{"date":"2026-11-20","time":"14:00"},
             "reminders":[{"offsetMinutes":-30}]}
            """);

        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        Assert.Contains(
            "Minutes from the due time",
            page.Html,
            StringComparison.Ordinal);
        Assert.Contains(
            page.Texts("section.group li"),
            text => text.StartsWith(
                "30 minutes before the due time (Fri 20 Nov 13:30)",
                StringComparison.Ordinal));
        Assert.DoesNotContain("start of the due day", page.Html, StringComparison.Ordinal);
    }

    // The notice's undo names its change in the query: the same form
    // sent for another change is another request, not a replay.
    [Fact]
    public async Task UndoNotice_SentForAnotherChange_IsNotAReplay()
    {
        var page = await UiPage.OpenAsync(_host, CapturePage);
        var first = PathOf(await page.SubmitAsync(Capture, ("title", "One")));
        page = await UiPage.OpenAsync(_host, CapturePage);
        var second = PathOf(await page.SubmitAsync(Capture, ("title", "Two")));
        var notice = await UiPage.OpenAsync(_host, first);
        var fields = notice.Fields("undo-notice");
        AssertWebChange(await notice.SendAsync(fields), "Undid: Create item");
        var changes = _host.Count("Changes");

        var other = await UiPage.OpenAsync(_host, second);
        var reply = await other.SendAsync(fields);

        Assert.NotEqual(HttpStatusCode.Redirect, reply.StatusCode);
        Assert.Equal(changes, _host.Count("Changes"));
        Assert.Contains(
            "Two",
            (await UiPage.OpenAsync(_host, "/inbox")).Texts("li.item > a"));
    }

    // The first named M1 regression test, from the web UI: one
    // completion moves a repeating item on by exactly one occurrence,
    // however often the form is sent. From the waiting list, whose
    // rows post their forms (a project's page did, until it updated
    // in place); next actions and a project's page update in place,
    // where InPlaceWriteTests and InPlaceTests repeat it.
    [Fact]
    public async Task CompletingARepeatingItem_AdvancesItExactlyOnce()
    {
        var id = await WeeklyAsync();
        await _host.ApiAsync(
            "PATCH",
            $"/api/items/{id}",
            """{"list":"waitingFor"}""");
        var path = "/waiting";
        var next = await UiPage.OpenAsync(_host, path);
        var fields = next.Fields($"complete-{id:N}");
        Assert.Equal("2026-11-13", fields["occurrence"]);

        var first = await next.SendAsync(fields);
        var again = await next.SendAsync(fields);
        var stale = await next.SendAsync(
            fields,
            ("key", Guid.NewGuid().ToString("N")));

        AssertWebChange(
            first,
            "Completed 'Water the ferns'; next on Fri 20 Nov");
        Assert.Equal(PathOf(first), PathOf(again));
        var refused = await UiPage.FromAsync(_host, path, stale);
        Assert.Contains(
            refused.Texts("[role=alert]"),
            text => text.Contains("not the current one", StringComparison.Ordinal));
        var item = JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
        Assert.Equal("2026-11-20", item["due"]!["date"]!.GetValue<string>());
        Assert.Equal(
            "FREQ=WEEKLY;BYDAY=FR",
            item["repeat"]!["rule"]!.GetValue<string>());
        Assert.Null(item["completedAt"]);
    }

    [Fact]
    public async Task ItemText_IsEncoded()
    {
        const string Title = "<script>alert('x')</script>";
        var id = await _host.CreateItemAsync(
            System.Text.Json.JsonSerializer.Serialize(
                new { title = Title, notes = "<b>bold</b>" }));

        foreach (var path in new[] { "/inbox", $"/items/{id}" })
        {
            var page = await UiPage.OpenAsync(_host, path);
            Assert.DoesNotContain("<script>alert", page.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("<b>bold</b>", page.Html, StringComparison.Ordinal);
            Assert.Contains("&lt;script&gt;", page.Html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Item_ThatIsNotThere_IsNotFound()
    {
        var reply = await _host.GetAsync($"/items/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, reply.StatusCode);
        Assert.Contains(
            "<h1>Not found</h1>",
            await reply.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }
}
