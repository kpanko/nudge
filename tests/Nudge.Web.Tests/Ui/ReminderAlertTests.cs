using System.Net;
using System.Text.Json.Nodes;
using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// What the reminder alerts ask the server (see
/// <see cref="ReminderAlertEndpoints"/>), on invented data: which
/// reminders have come due and when the next one does, and
/// completing an item from its alert. The clock is at 23:30 on
/// Friday 13 November 2026 in New York, the owner's zone.
/// </summary>
public sealed class ReminderAlertTests : IAsyncLifetime
{
    /// <summary>04:30 UTC on the 14th: 23:30 on the 13th in New York.
    /// </summary>
    private static readonly DateTimeOffset Now =
        new(2026, 11, 14, 4, 30, 0, TimeSpan.Zero);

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

    private Task<Guid> ItemAsync(string json)
    {
        return _host.CreateItemAsync(json);
    }

    /// <summary>Due today, with a reminder at 09:00 that has fired.
    /// </summary>
    private Task<Guid> FiredAsync(string title = "Call the plumber")
    {
        return ItemAsync(
            "{\"title\":\"" + title + "\",\"list\":\"nextAction\","
            + "\"due\":{\"date\":\"2026-11-13\"},"
            + "\"reminders\":[{\"offsetMinutes\":540}]}");
    }

    /// <summary>Every Friday, due today, reminded at 09:00.</summary>
    private Task<Guid> WeeklyAsync()
    {
        return ItemAsync(
            """
            {
              "title": "Water the ferns",
              "list": "nextAction",
              "due": { "date": "2026-11-13" },
              "repeat": { "rule": "FREQ=WEEKLY;BYDAY=FR",
                          "mode": "fixedSchedule" },
              "reminders": [ { "offsetMinutes": 540 } ]
            }
            """);
    }

    private async Task<JsonNode> DueAsync()
    {
        var reply = await _host.GetAsync(ReminderAlertEndpoints.DuePath);
        var text = await reply.Content.ReadAsStringAsync();
        Assert.True(reply.StatusCode == HttpStatusCode.OK, text);
        Assert.Contains("no-store", reply.Headers.CacheControl!.ToString());
        return JsonNode.Parse(text)!;
    }

    /// <summary>The page's antiforgery token, from the alerts'
    /// element, as reminders.js reads it.</summary>
    private async Task<string> TokenAsync()
    {
        var page = await UiPage.OpenAsync(_host, "/today");
        return page.Document
            .QuerySelector(
                "#reminder-alerts input[name='__RequestVerificationToken']")!
            .GetAttribute("value")!;
    }

    private Task<HttpResponseMessage> CompleteAsync(
        Dictionary<string, string> fields)
    {
        return _host.SendAsync(
            HttpMethod.Post,
            ReminderAlertEndpoints.CompletePath,
            new FormUrlEncodedContent(fields));
    }

    private async Task<Dictionary<string, string>> FieldsAsync(
        Guid item,
        string occurrence = "")
    {
        return new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = await TokenAsync(),
            ["key"] = WebWrites.NewKey(),
            ["item"] = item.ToString(),
            ["occurrence"] = occurrence,
        };
    }

    private async Task<bool> IsCompletedAsync(Guid id)
    {
        var (_, body) = await _host.ApiAsync("GET", $"/api/items/{id}");
        return body!["completedAt"] is not null;
    }

    [Fact]
    public async Task Due_ListsFiredReminders_AndWhenTheNextFires()
    {
        var fired = await FiredAsync();
        var done = await FiredAsync("Already done");
        await _host.ApiAsync("POST", $"/api/items/{done}/complete");
        // 00:00 on the 14th in New York: in half an hour.
        await ItemAsync(
            """
            {"title":"Fires at midnight","list":"nextAction",
             "due":{"date":"2026-11-14"},"reminders":[{"offsetMinutes":0}]}
            """);

        var due = await DueAsync();

        var only = Assert.Single(due["due"]!.AsArray())!;
        Assert.Equal(fired.ToString(), only["itemId"]!.GetValue<string>());
        Assert.Equal("Call the plumber", only["title"]!.GetValue<string>());
        Assert.Equal($"/items/{fired}", only["url"]!.GetValue<string>());
        Assert.Equal(
            "2026-11-13T14:00:00Z",
            only["firedAt"]!.GetValue<string>());
        Assert.Equal("Today 09:00", only["when"]!.GetValue<string>());
        Assert.Equal("", only["occurrence"]!.GetValue<string>());
        Assert.EndsWith(
            "-" + new DateTimeOffset(2026, 11, 13, 14, 0, 0, TimeSpan.Zero)
                .ToUnixTimeSeconds(),
            only["key"]!.GetValue<string>());
        Assert.Equal("2026-11-14T05:00:00Z", due["next"]!.GetValue<string>());
    }

    // A reminder whose fire time is past the last date there is does
    // not fire, and does not keep the others from being listed.
    [Fact]
    public async Task Due_SkipsAReminderPastTheLastDate()
    {
        var fired = await FiredAsync();
        await ItemAsync(
            """
            {"title":"At the end of time","list":"nextAction",
             "due":{"date":"9999-12-31"},
             "reminders":[{"offsetMinutes":1440}]}
            """);

        var due = await DueAsync();

        var only = Assert.Single(due["due"]!.AsArray())!;
        Assert.Equal(fired.ToString(), only["itemId"]!.GetValue<string>());
        Assert.Null(due["next"]);
        Assert.Equal(
            ["Call the plumber"],
            (await UiPage.OpenAsync(_host, "/notifications")).Texts("li.item > a"));
    }

    [Fact]
    public async Task Due_IsEmpty_WithNoNext_WhenNothingIsSet()
    {
        await ItemAsync("""{"title":"No reminder"}""");

        var due = await DueAsync();

        Assert.Empty(due["due"]!.AsArray());
        Assert.Null(due["next"]);
    }

    // The key names the firing: the same reminder, due again on
    // another day, is a new alert, not one the browser dismissed.
    [Fact]
    public async Task Due_Key_ChangesWhenTheItemIsRescheduled()
    {
        var id = await FiredAsync();
        var before = (await DueAsync())["due"]![0]!["key"]!.GetValue<string>();

        var (status, _) = await _host.ApiAsync(
            "PUT",
            $"/api/items/{id}/due",
            """{"date":"2026-11-12"}""");
        Assert.Equal(HttpStatusCode.OK, status);
        var after = (await DueAsync())["due"]![0]!["key"]!.GetValue<string>();

        Assert.NotEqual(before, after);
        Assert.Equal(before.Split('-')[0], after.Split('-')[0]);
    }

    [Fact]
    public async Task Due_ForARepeatingItem_NamesTheOccurrence()
    {
        await WeeklyAsync();

        var only = Assert.Single((await DueAsync())["due"]!.AsArray())!;

        Assert.Equal("2026-11-13", only["occurrence"]!.GetValue<string>());
    }

    [Fact]
    public async Task Due_NeedsTheOwner()
    {
        await FiredAsync();

        var reply = await _host.SendAsync(
            HttpMethod.Get,
            ReminderAlertEndpoints.DuePath,
            withCookies: false);

        Assert.Equal(HttpStatusCode.Redirect, reply.StatusCode);
        Assert.StartsWith(
            "https://localhost/signin?returnUrl=",
            reply.Headers.Location!.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Due_RefusesAnApiToken()
    {
        await FiredAsync();

        var (status, _) = await _host.ApiAsync(
            "GET",
            ReminderAlertEndpoints.DuePath);

        Assert.NotEqual(HttpStatusCode.OK, status);
    }

    [Fact]
    public async Task Complete_CompletesTheItem_AsAWebWriteWithUndo()
    {
        var id = await FiredAsync();

        var reply = await CompleteAsync(await FieldsAsync(id));

        var text = await reply.Content.ReadAsStringAsync();
        Assert.True(reply.StatusCode == HttpStatusCode.OK, text);
        var changeId = JsonNode.Parse(text)!["changeId"]!.GetValue<long>();
        Assert.True(await IsCompletedAsync(id));
        var change = _host.LastChange()!.Value;
        Assert.Equal(changeId, change.Id);
        Assert.Equal("web", change.Source);
        Assert.Contains("Call the plumber", change.Description);
        Assert.Equal(
            ("POST", $"/api/items/{id}/complete"),
            _host.LastRecord());
        Assert.Empty((await DueAsync())["due"]!.AsArray());
        // The page it goes back to offers Undo.
        var page = await UiPage.OpenAsync(_host, $"/today?change={changeId}");
        Assert.True(page.HasForm("undo-notice"));
    }

    [Fact]
    public async Task Complete_SentTwice_AdvancesARepeatingItemOnce()
    {
        var id = await WeeklyAsync();
        var fields = await FieldsAsync(id, "2026-11-13");

        var first = await CompleteAsync(fields);
        var second = await CompleteAsync(fields);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(
            JsonNode.Parse(await first.Content.ReadAsStringAsync())!
                ["changeId"]!.GetValue<long>(),
            JsonNode.Parse(await second.Content.ReadAsStringAsync())!
                ["changeId"]!.GetValue<long>());
        var (_, body) = await _host.ApiAsync("GET", $"/api/items/{id}");
        Assert.Equal(
            "2026-11-20",
            body!["due"]!["date"]!.GetValue<string>());
    }

    // An alert left open from last week cannot complete this week's.
    [Fact]
    public async Task Complete_OfAnOldOccurrence_IsRefusedInWords()
    {
        var id = await WeeklyAsync();

        var reply = await CompleteAsync(await FieldsAsync(id, "2026-11-06"));

        Assert.Equal(HttpStatusCode.Conflict, reply.StatusCode);
        var error = JsonNode.Parse(await reply.Content.ReadAsStringAsync())!
            ["error"]!.GetValue<string>();
        Assert.False(string.IsNullOrWhiteSpace(error));
        var (_, body) = await _host.ApiAsync("GET", $"/api/items/{id}");
        Assert.Equal(
            "2026-11-13",
            body!["due"]!["date"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("item", "not-an-id")]
    [InlineData("occurrence", "13 Nov")]
    [InlineData("key", "made-up")]
    public async Task Complete_WithABadField_IsRefused(
        string field,
        string value)
    {
        var id = await FiredAsync();
        var fields = await FieldsAsync(id);
        fields[field] = value;

        var reply = await CompleteAsync(fields);

        Assert.Equal(HttpStatusCode.Conflict, reply.StatusCode);
        Assert.False(await IsCompletedAsync(id));
    }

    [Fact]
    public async Task Complete_WithoutTheAntiforgeryToken_IsRefused()
    {
        var id = await FiredAsync();
        var fields = await FieldsAsync(id);
        fields.Remove("__RequestVerificationToken");

        var reply = await CompleteAsync(fields);

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        Assert.Contains(
            "Reload",
            JsonNode.Parse(await reply.Content.ReadAsStringAsync())!
                ["error"]!.GetValue<string>());
        Assert.False(await IsCompletedAsync(id));
    }

    [Fact]
    public async Task Complete_NeedsTheOwner()
    {
        var id = await FiredAsync();
        var fields = await FieldsAsync(id);

        var reply = await _host.SendAsync(
            HttpMethod.Post,
            ReminderAlertEndpoints.CompletePath,
            new FormUrlEncodedContent(fields),
            withCookies: false);

        Assert.Equal(HttpStatusCode.Redirect, reply.StatusCode);
        Assert.False(await IsCompletedAsync(id));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/notifications")]
    [InlineData("/projects")]
    public async Task SignedInPages_CarryTheAlerts_HiddenUntilFilledIn(
        string path)
    {
        var page = await UiPage.OpenAsync(_host, path);

        var alerts = page.Document.QuerySelector("#reminder-alerts")!;
        Assert.True(alerts.HasAttribute("hidden"));
        Assert.True(alerts.HasAttribute("data-permanent"));
        Assert.Equal(
            ReminderAlertEndpoints.DuePath,
            alerts.GetAttribute("data-source"));
        Assert.Equal(
            ReminderAlertEndpoints.CompletePath,
            alerts.GetAttribute("data-complete"));
        Assert.Contains(
            page.Document.QuerySelectorAll("script"),
            script => script.GetAttribute("src")?.Contains("reminders")
                == true);
    }

    [Fact]
    public async Task ThePageSignedOutOn_HasNoAlerts()
    {
        var reply = await _host.GetAsync("/signed-out", withCookies: false);
        var html = await reply.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        Assert.DoesNotContain("reminder-alerts", html);
    }

    private async Task<HttpResponseMessage> AnswerAsync(
        Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = await TokenAsync();
        return await _host.SendAsync(
            HttpMethod.Post,
            ReminderAlertEndpoints.AnswerPath,
            new FormUrlEncodedContent(fields));
    }

    /// <summary>What reminders.js sends for the only alert.</summary>
    private async Task<Dictionary<string, string>> OnlyAlertAsync(
        string until = "")
    {
        var only = Assert.Single((await DueAsync())["due"]!.AsArray())!;
        return new Dictionary<string, string>
        {
            ["id"] = Guid.NewGuid().ToString(),
            ["item"] = only["itemId"]!.GetValue<string>(),
            ["reminder"] = only["reminderId"]!.GetValue<string>(),
            ["firedAt"] = only["firedAt"]!.GetValue<string>(),
            ["until"] = until,
        };
    }

    private async Task<JsonArray> SyncedAnswersAsync()
    {
        var (_, body) = await _host.ApiAsync("GET", "/api/sync");
        return body!["answers"]!.AsArray();
    }

    // The phone hears of it in its next sync, and the alert goes in
    // every browser; the Notifications page keeps the reminder.
    [Fact]
    public async Task Dismiss_ReachesThePhone_AndUndoTakesItBack()
    {
        await FiredAsync();
        var fields = await OnlyAlertAsync();

        var first = await AnswerAsync(fields);
        var again = await AnswerAsync(fields);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Empty((await DueAsync())["due"]!.AsArray());
        var answer = Assert.Single(await SyncedAnswersAsync())!;
        Assert.Equal("dismissed", answer["kind"]!.GetValue<string>());
        Assert.Equal(fields["id"], answer["id"]!.GetValue<string>());
        Assert.Equal(
            fields["reminder"],
            answer["reminderId"]!.GetValue<string>());
        Assert.Equal(
            "2026-11-13T14:00:00Z",
            answer["fireAt"]!.GetValue<string>());
        Assert.Equal(
            ["Call the plumber"],
            (await UiPage.OpenAsync(_host, "/notifications")).Texts("li.item > a"));

        var undone = await AnswerAsync(new() { ["undo"] = fields["id"] });

        Assert.Equal(HttpStatusCode.OK, undone.StatusCode);
        Assert.Single((await DueAsync())["due"]!.AsArray());
        Assert.Empty(await SyncedAnswersAsync());
    }

    [Fact]
    public async Task Snooze_LeavesItOutUntilItsEnd()
    {
        await FiredAsync();

        await AnswerAsync(await OnlyAlertAsync("2026-11-14T05:30:00.000Z"));

        Assert.Empty((await DueAsync())["due"]!.AsArray());
        var answer = Assert.Single(await SyncedAnswersAsync())!;
        Assert.Equal("snoozed", answer["kind"]!.GetValue<string>());
        Assert.Equal(
            "2026-11-14T05:30:00Z",
            answer["until"]!.GetValue<string>());

        ((FixedClock)_host.Factory.Clock!).Now = Now.AddHours(1);
        var back = Assert.Single((await DueAsync())["due"]!.AsArray())!;
        Assert.Equal(
            "2026-11-14T05:30:00Z",
            back["since"]!.GetValue<string>());
    }

    // One held up on its way counts from when it was made, so that
    // it does not beat what the phone answered meanwhile.
    [Fact]
    public async Task AnAnswerHeldUp_CountsFromWhenItWasMade()
    {
        await FiredAsync();
        var fields = await OnlyAlertAsync();
        fields["ago"] = "20000";

        await AnswerAsync(fields);

        var answer = Assert.Single(await SyncedAnswersAsync())!;
        Assert.Equal(
            Now.AddSeconds(-20),
            answer["at"]!.GetValue<DateTimeOffset>());
    }

    [Fact]
    public async Task Answer_ToWhatNoLongerFires_IsRefused()
    {
        var id = await FiredAsync();
        var fields = await OnlyAlertAsync();
        await _host.ApiAsync("POST", $"/api/items/{id}/complete");

        var reply = await AnswerAsync(fields);

        Assert.Equal(HttpStatusCode.Conflict, reply.StatusCode);
        Assert.Empty(await SyncedAnswersAsync());
    }

    [Fact]
    public async Task Answer_WithoutTheAntiforgeryToken_IsRefused()
    {
        await FiredAsync();

        var reply = await _host.SendAsync(
            HttpMethod.Post,
            ReminderAlertEndpoints.AnswerPath,
            new FormUrlEncodedContent(await OnlyAlertAsync()));

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        Assert.Single((await DueAsync())["due"]!.AsArray());
    }
}
