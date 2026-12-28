using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Nudge.Web.Components;
using Nudge.Web.Data;

namespace Nudge.Web.Tests.Api;

/// <summary>POST /api/deliveries, the delivery log, and what it
/// does to Missed reminders.</summary>
public sealed class DeliveryTests : IDisposable
{
    /// <summary>The fixed reminder of <see cref="ItemAsync"/>.
    /// </summary>
    private static readonly DateTimeOffset FireAt =
        new(2026, 11, 13, 18, 0, 0, TimeSpan.Zero);

    private readonly Api _api = new();

    public void Dispose()
    {
        _api.Dispose();
    }

    /// <summary>An item with one reminder at <see cref="FireAt"/>;
    /// its id and the reminder's.</summary>
    private async Task<(string Item, string Reminder)> ItemAsync()
    {
        var item = await _api.CreateItemAsync(
            """
            {"title":"Call the plumber",
             "reminders":[{"at":"2026-11-13T18:00:00Z"}]}
            """);
        return (
            item["id"]!.GetValue<string>(),
            item["reminders"]![0]!["id"]!.GetValue<string>());
    }

    private static string Entry(
        string item,
        string reminder,
        string kind,
        DateTimeOffset at,
        DateTimeOffset? until = null,
        Guid? id = null,
        DateTimeOffset? fireAt = null)
    {
        var entry = new JsonObject
        {
            ["id"] = (id ?? Guid.NewGuid()).ToString(),
            ["itemId"] = item,
            ["reminderId"] = reminder,
            ["fireAt"] = (fireAt ?? FireAt).ToString("O"),
            ["kind"] = kind,
            ["at"] = at.ToString("O"),
        };
        if (until is { } u)
        {
            entry["until"] = u.ToString("O");
        }

        return entry.ToJsonString();
    }

    private Task<Reply> PostAsync(params string[] entries)
    {
        return _api.SendAsync(
            "POST",
            "/api/deliveries",
            $$"""{"deliveries":[{{string.Join(",", entries)}}]}""");
    }

    private async Task<T> QueryAsync<T>(Func<UiQueries, Task<T>> query)
    {
        using var scope = _api.Services.CreateScope();
        return await query(
            scope.ServiceProvider.GetRequiredService<UiQueries>());
    }

    [Fact]
    public async Task Post_StoresEachEntryOnce_AndIsNotAChange()
    {
        var (item, reminder) = await ItemAsync();
        var changes = _api.Count("Changes");
        var id = Guid.NewGuid();
        var shown = Entry(item, reminder, "shown", FireAt, id: id);

        var first = await PostAsync(
            Entry(item, reminder, "fired", FireAt),
            shown);
        var again = await PostAsync(shown);

        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal(2, first.Json["stored"]!.GetValue<int>());
        Assert.Equal(1, again.Json["received"]!.GetValue<int>());
        Assert.Equal(0, again.Json["stored"]!.GetValue<int>());
        Assert.Equal(2, _api.Count("Deliveries"));
        Assert.Equal(changes, _api.Count("Changes"));
    }

    [Theory]
    [InlineData("""{"deliveries":{}}""")]
    [InlineData("""{"deliveries":[{"kind":"shown"}]}""")]
    [InlineData("not json")]
    public async Task Post_RefusesAMalformedBody(string body)
    {
        var reply = await _api.SendAsync("POST", "/api/deliveries", body);

        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal(0, _api.Count("Deliveries"));
    }

    [Theory]
    [InlineData("opened")]
    [InlineData("3")]
    [InlineData("fired,shown")]
    [InlineData("Shown")]
    [InlineData("pushed")]
    public async Task Post_RefusesAnUnknownKind(string kind)
    {
        var (item, reminder) = await ItemAsync();

        var reply = await PostAsync(Entry(item, reminder, kind, FireAt));

        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Contains("kind", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_TakesARescheduleFromTheNotification()
    {
        var (item, reminder) = await ItemAsync();

        var reply = await PostAsync(
            Entry(item, reminder, "rescheduled", FireAt));

        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Contains("Rescheduled", _api.Rows("Deliveries")[0]);
    }

    [Fact]
    public async Task Post_RefusesASnoozeWithoutUntil()
    {
        var (item, reminder) = await ItemAsync();

        var reply = await PostAsync(Entry(item, reminder, "snoozed", FireAt));

        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
    }

    [Fact]
    public async Task Post_RefusesTooManyEntries()
    {
        var (item, reminder) = await ItemAsync();
        var entries = Enumerable
            .Range(0, 501)
            .Select(_ => Entry(item, reminder, "fired", FireAt))
            .ToArray();

        var reply = await PostAsync(entries);

        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
    }

    [Fact]
    public async Task Post_DropsEntriesOlderThanThirtyDays()
    {
        var (item, reminder) = await ItemAsync();
        await PostAsync(
            Entry(
                item,
                reminder,
                "fired",
                FireAt,
                fireAt: Api.Start.AddDays(-31)));
        Assert.Equal(0, _api.Count("Deliveries"));

        await PostAsync(Entry(item, reminder, "fired", FireAt));
        _api.Clock.Now = FireAt.AddDays(31);
        await PostAsync(
            Entry(item, reminder, "fired", FireAt, fireAt: FireAt.AddDays(30)));

        Assert.Single(_api.Rows("Deliveries"));
    }

    private Task<OpenReminders> OpenAsync()
    {
        return QueryAsync(q => q.OpenRemindersAsync());
    }

    private async Task<int> UnansweredAsync()
    {
        return (await QueryAsync(q => q.CountsAsync())).Unanswered;
    }

    [Fact]
    public async Task ASnoozedReminder_IsSnoozed_UntilItComesBack()
    {
        var (item, reminder) = await ItemAsync();
        _api.Clock.Now = FireAt.AddMinutes(5);
        Assert.Single((await OpenAsync()).Active);

        await PostAsync(
            Entry(
                item,
                reminder,
                "snoozed",
                FireAt.AddMinutes(1),
                until: FireAt.AddMinutes(11)));

        var open = await OpenAsync();
        Assert.Empty(open.Active);
        Assert.Empty(open.Missed);
        Assert.Equal(
            FireAt.AddMinutes(11),
            Assert.Single(open.Snoozed).SnoozedUntil);
        Assert.Equal(0, await UnansweredAsync());
        Assert.Empty((await QueryAsync(q => q.AlertsAsync())).Due);

        _api.Clock.Now = FireAt.AddMinutes(12);
        open = await OpenAsync();
        Assert.Null(Assert.Single(open.Active).SnoozedUntil);
        Assert.Empty(open.Snoozed);
        Assert.Equal(1, await UnansweredAsync());
    }

    // The first to come back is first, whichever fired first.
    [Fact]
    public async Task SnoozedReminders_AreInTheOrderTheyComeBack()
    {
        var (first, firstReminder) = await ItemAsync();
        var (second, secondReminder) = await ItemAsync();
        _api.Clock.Now = FireAt.AddMinutes(5);
        await PostAsync(
            Entry(
                first,
                firstReminder,
                "snoozed",
                FireAt.AddMinutes(1),
                until: FireAt.AddHours(3)),
            Entry(
                second,
                secondReminder,
                "snoozed",
                FireAt.AddMinutes(1),
                until: FireAt.AddHours(1)));

        Assert.Equal(
            [FireAt.AddHours(1), FireAt.AddHours(3)],
            (await OpenAsync()).Snoozed.Select(r => r.SnoozedUntil!.Value));
    }

    // A reminder at a fixed time stays put when the item moves.
    [Fact]
    public async Task ARescheduledReminder_IsLeftOut()
    {
        var (item, reminder) = await ItemAsync();
        _api.Clock.Now = FireAt.AddMinutes(5);

        await PostAsync(
            Entry(item, reminder, "rescheduled", FireAt.AddMinutes(1)));

        Assert.True((await OpenAsync()).IsEmpty);
        Assert.Equal(0, await UnansweredAsync());
    }

    [Fact]
    public async Task AReminderSwipedAfterASnooze_IsActive()
    {
        var (item, reminder) = await ItemAsync();
        _api.Clock.Now = FireAt.AddMinutes(5);

        await PostAsync(
            Entry(
                item,
                reminder,
                "snoozed",
                FireAt.AddMinutes(1),
                until: FireAt.AddHours(2)),
            Entry(item, reminder, "swiped", FireAt.AddMinutes(3)));

        Assert.Single((await OpenAsync()).Active);
    }

    // The phone keeps one up until it is answered, however old.
    [Fact]
    public async Task AReminderShownOnThePhone_StaysActive()
    {
        var (item, reminder) = await ItemAsync();
        await PostAsync(
            Entry(item, reminder, "shown", FireAt.AddSeconds(2)));
        _api.Clock.Now = FireAt.AddDays(3);

        var active = Assert.Single((await OpenAsync()).Active);

        Assert.Equal(FireAt.AddSeconds(2), active.Phone?.ShownAt);
    }

    [Fact]
    public async Task AReminderNoPhoneShowed_IsMissedAfterADay()
    {
        await ItemAsync();
        _api.Clock.Now = FireAt.AddDays(1).AddMinutes(-1);
        Assert.Single((await OpenAsync()).Active);

        _api.Clock.Now = FireAt.AddDays(1);

        var open = await OpenAsync();
        Assert.Empty(open.Active);
        Assert.Single(open.Missed);
        Assert.Equal(1, await UnansweredAsync());
    }

    // The day counts from the end of the snooze.
    [Fact]
    public async Task AReminderBackFromALongSnooze_IsActive()
    {
        var (item, reminder) = await ItemAsync();
        await PostAsync(
            Entry(
                item,
                reminder,
                "snoozed",
                FireAt.AddMinutes(1),
                until: FireAt.AddDays(2)));

        _api.Clock.Now = FireAt.AddDays(2).AddHours(1);
        Assert.Single((await OpenAsync()).Active);

        _api.Clock.Now = FireAt.AddDays(3).AddHours(1);
        Assert.Single((await OpenAsync()).Missed);
    }

    [Fact]
    public async Task DeliveryLog_GroupsEntriesByFiring_LatestFirst()
    {
        var (item, reminder) = await ItemAsync();
        _api.Clock.Now = FireAt.AddDays(2);
        var later = FireAt.AddDays(1);
        await PostAsync(
            Entry(item, reminder, "shown", FireAt.AddSeconds(2)),
            Entry(item, reminder, "fired", FireAt),
            Entry(item, reminder, "fired", later, fireAt: later));

        var log = await QueryAsync(q => q.DeliveriesAsync());

        Assert.Equal([later, FireAt], log.Select(f => f.FireAt));
        Assert.Equal(
            [DeliveryKind.Fired, DeliveryKind.Shown],
            log[1].Entries.Select(e => e.Kind));
        Assert.Equal("Call the plumber", log[0].Title);
    }

    [Fact]
    public async Task DeliveryLog_KeepsADeletedItemsTitle_AndSaysItIsDeleted()
    {
        var (item, reminder) = await ItemAsync();
        _api.Clock.Now = FireAt.AddHours(1);
        await PostAsync(Entry(item, reminder, "fired", FireAt));
        await _api.WriteAsync("DELETE", $"/api/items/{item}");

        var firing = Assert.Single(await QueryAsync(q => q.DeliveriesAsync()));

        Assert.Equal("Call the plumber", firing.Title);
        Assert.True(firing.Deleted);
    }

    // The soak's verdict: each firing shown within two minutes, late,
    // not at all, or too recent to judge.
    [Fact]
    public async Task Summary_CountsOnTimeLateNotShownAndJustDue()
    {
        var (item, reminder) = await ItemAsync();
        var late = FireAt.AddHours(1);
        var missed = FireAt.AddHours(2);
        var recent = FireAt.AddHours(3);
        _api.Clock.Now = recent.AddMinutes(5);
        await PostAsync(
            Entry(item, reminder, "fired", FireAt),
            Entry(item, reminder, "shown", FireAt.AddSeconds(30)),
            Entry(item, reminder, "shown", late.AddMinutes(3), fireAt: late),
            Entry(item, reminder, "fired", missed, fireAt: missed),
            Entry(item, reminder, "blocked", missed, fireAt: missed),
            Entry(item, reminder, "fired", recent, fireAt: recent));

        var summary = DeliverySummary.Of(
            await QueryAsync(q => q.DeliveriesAsync()),
            _api.Clock.Now);

        Assert.Equal(new DeliverySummary(1, 1, 1, 1), summary);
        Assert.Equal(4, summary.Total);
        Assert.False(summary.AllOnTime);
    }

    [Fact]
    public async Task Summary_AllShownOnTime_IsAllOnTime()
    {
        var (item, reminder) = await ItemAsync();
        _api.Clock.Now = FireAt.AddHours(1);
        await PostAsync(
            Entry(item, reminder, "shown", FireAt.AddMinutes(2)));

        var summary = DeliverySummary.Of(
            await QueryAsync(q => q.DeliveriesAsync()),
            _api.Clock.Now);

        Assert.Equal(new DeliverySummary(1, 0, 0, 0), summary);
        Assert.True(summary.AllOnTime);
    }

    // What a phone is told: the last answer to a firing, if it was a
    // snooze or a dismissal, for as long as the log is kept.
    [Fact]
    public async Task Sync_GivesTheLastSnooze_UntilItIsSwipedOrOld()
    {
        var (item, reminder) = await ItemAsync();
        _api.Clock.Now = FireAt.AddMinutes(5);
        async Task<JsonArray> AnswersAsync()
        {
            var reply = await _api.SendAsync("GET", "/api/sync");
            return JsonNode.Parse(reply.Body)!["answers"]!.AsArray();
        }

        Assert.Empty(await AnswersAsync());
        await PostAsync(
            Entry(
                item,
                reminder,
                "snoozed",
                FireAt.AddMinutes(1),
                until: FireAt.AddMinutes(11)));
        var given = Assert.Single(await AnswersAsync())!;
        Assert.Equal(reminder, given["reminderId"]!.GetValue<string>());

        _api.Clock.Now = FireAt.AddDays(29);
        Assert.Single(await AnswersAsync());
        _api.Clock.Now = FireAt.AddDays(31);
        Assert.Empty(await AnswersAsync());

        _api.Clock.Now = FireAt.AddMinutes(20);
        await PostAsync(
            Entry(item, reminder, "swiped", FireAt.AddMinutes(12)));
        Assert.Empty(await AnswersAsync());
    }
}
