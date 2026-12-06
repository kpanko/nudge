using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Nudge.Web.Auth;
using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The quick date choices on a list's rows: the day each one sets,
/// from every day of the week and in the owner's time zone, and the
/// write they send, made as a page's circuit makes it: the item
/// page's reschedule, so a repeating item moves one occurrence and
/// keeps its rule and reminders.
/// </summary>
public sealed class QuickDatesTests : IAsyncLifetime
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

    private static Dictionary<string, DateOnly> Choices(DateOnly today)
    {
        return QuickDates.For(today).ToDictionary(c => c.Name, c => c.Date);
    }

    // Monday 30 November to Sunday 6 December 2026.
    [Theory]
    [InlineData("2026-11-30", "2026-12-05", "2026-12-07")]
    [InlineData("2026-12-01", "2026-12-05", "2026-12-07")]
    [InlineData("2026-12-02", "2026-12-05", "2026-12-07")]
    [InlineData("2026-12-03", "2026-12-05", "2026-12-07")]
    [InlineData("2026-12-04", "2026-12-05", "2026-12-07")]
    [InlineData("2026-12-05", "2026-12-12", "2026-12-07")]
    [InlineData("2026-12-06", "2026-12-12", "2026-12-07")]
    public void Choices_FromEveryDayOfTheWeek(
        string today,
        string weekend,
        string nextWeek)
    {
        var day = DateOnly.Parse(today);

        var choices = QuickDates.For(day);

        Assert.Equal(
            ["Today", "Tomorrow", "This weekend", "Next week"],
            choices.Select(c => c.Name));
        Assert.Equal(day, choices[0].Date);
        Assert.Equal(day.AddDays(1), choices[1].Date);
        Assert.Equal(DateOnly.Parse(weekend), choices[2].Date);
        Assert.Equal(DayOfWeek.Saturday, choices[2].Date.DayOfWeek);
        Assert.Equal(DateOnly.Parse(nextWeek), choices[3].Date);
        Assert.Equal(DayOfWeek.Monday, choices[3].Date.DayOfWeek);
    }

    [Fact]
    public void Choices_CrossTheEndOfAYear()
    {
        var choices = Choices(new DateOnly(2026, 12, 31));

        Assert.Equal(new DateOnly(2027, 1, 1), choices["Tomorrow"]);
        Assert.Equal(new DateOnly(2027, 1, 2), choices["This weekend"]);
        Assert.Equal(new DateOnly(2027, 1, 4), choices["Next week"]);
    }

    // One instant is a different day for owners in different zones:
    // late Saturday evening in New York is already Sunday in Auckland
    // and still Saturday afternoon in Los Angeles.
    [Theory]
    [InlineData("America/New_York", "2026-12-05")]
    [InlineData("America/Los_Angeles", "2026-12-05")]
    [InlineData("Pacific/Auckland", "2026-12-06")]
    [InlineData("Europe/London", "2026-12-06")]
    public void Today_IsTheOwners(
        string zone,
        string today)
    {
        var instant = new DateTimeOffset(2026, 12, 6, 3, 30, 0, TimeSpan.Zero);

        var day = QuickDates.Today(
            instant,
            TimeZoneInfo.FindSystemTimeZoneById(zone));

        Assert.Equal(DateOnly.Parse(today), day);
    }

    // A minute either side of midnight in New York decides whether
    // This weekend is tomorrow or a week away.
    [Fact]
    public void Choices_TurnAtTheOwnersMidnight()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var friday = new DateTimeOffset(2026, 12, 5, 4, 59, 0, TimeSpan.Zero);
        var saturday = friday.AddMinutes(2);

        var before = Choices(QuickDates.Today(friday, zone));
        var after = Choices(QuickDates.Today(saturday, zone));

        Assert.Equal(new DateOnly(2026, 12, 5), before["This weekend"]);
        Assert.Equal(new DateOnly(2026, 12, 12), after["This weekend"]);
    }

    /// <summary>A circuit's scope: open, with the owner.</summary>
    private async Task<WebWriteResult> InCircuitAsync(
        Func<WebWrites, Task<WebWriteResult>> write)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await services
            .GetRequiredService<InPlaceCircuit>()
            .OnCircuitOpenedAsync(null!, CancellationToken.None);
        var owner = new ClaimsPrincipal(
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
        var authentication = (IHostEnvironmentAuthenticationStateProvider)
            services.GetRequiredService<AuthenticationStateProvider>();
        authentication.SetAuthenticationState(
            Task.FromResult(new AuthenticationState(owner)));
        return await write(services.GetRequiredService<WebWrites>());
    }

    private async Task<JsonNode> ItemAsync(Guid id)
    {
        return JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
    }

    private Task<Guid> WeeklyAsync()
    {
        return _host.CreateItemAsync(
            """
            {
              "title": "Water the ferns",
              "list": "nextAction",
              "due": { "date": "2026-11-13", "time": "08:00" },
              "repeat": { "rule": "FREQ=WEEKLY;BYDAY=FR",
                          "mode": "fixedSchedule" },
              "reminders": [{ "offsetMinutes": -30 }]
            }
            """);
    }

    [Fact]
    public async Task OnARepeatingItem_MovesOneOccurrence_AndKeepsTheRule()
    {
        var id = await WeeklyAsync();
        var before = await ItemAsync(id);
        var tomorrow = Choices(new DateOnly(2026, 11, 13))["Tomorrow"];
        var key = WebWrites.NewKey();
        var changes = _host.Count("Changes");

        var result = await InCircuitAsync(
            writes => QuickDates.SetAsync(writes, key, id, tomorrow));
        var again = await InCircuitAsync(
            writes => QuickDates.SetAsync(writes, key, id, tomorrow));

        Assert.Null(result.Error);
        Assert.Equal(result.ChangeId, again.ChangeId);
        Assert.Equal(changes + 1, _host.Count("Changes"));
        var last = _host.LastChange()!.Value;
        Assert.Equal(result.ChangeId, last.Id);
        Assert.Equal("web", last.Source);
        Assert.Equal(("PUT", $"/api/items/{id}/due"), _host.LastRecord());

        var item = await ItemAsync(id);
        Assert.Equal("2026-11-14", item["due"]!["date"]!.GetValue<string>());
        Assert.Equal(
            before["due"]!["time"]!.ToJsonString(),
            item["due"]!["time"]!.ToJsonString());
        Assert.Equal(
            before["repeat"]!.ToJsonString(),
            item["repeat"]!.ToJsonString());
        Assert.Equal(
            before["reminders"]!.ToJsonString(),
            item["reminders"]!.ToJsonString());

        var undo = await InCircuitAsync(
            writes => writes.UndoAsync(
                WebWrites.NewKey(),
                result.ChangeId!.Value));
        Assert.Null(undo.Error);
        Assert.Equal(
            before.ToJsonString(),
            (await ItemAsync(id)).ToJsonString());
    }

    // Clear is not offered on a repeating item; sent anyway, it is
    // refused and nothing changes.
    [Fact]
    public async Task Clear_OnARepeatingItem_IsRefused()
    {
        var id = await WeeklyAsync();
        var before = await _host.ItemJsonAsync(id);
        var changes = _host.Count("Changes");

        var result = await InCircuitAsync(
            writes => QuickDates.SetAsync(
                writes,
                WebWrites.NewKey(),
                id,
                null));

        Assert.NotNull(result.Error);
        Assert.Equal(changes, _host.Count("Changes"));
        Assert.Equal(before, await _host.ItemJsonAsync(id));
    }

    [Fact]
    public async Task Clear_TakesOffTheDueDate_AndUndoPutsItBack()
    {
        var id = await _host.CreateItemAsync(
            """
            {"title":"Post the parcel","list":"nextAction",
             "due":{"date":"2026-11-16"}}
            """);
        var before = await _host.ItemJsonAsync(id);

        var result = await InCircuitAsync(
            writes => QuickDates.SetAsync(
                writes,
                WebWrites.NewKey(),
                id,
                null));

        Assert.Null(result.Error);
        Assert.Equal("web", _host.LastChange()!.Value.Source);
        Assert.Null((await ItemAsync(id))["due"]);
        await InCircuitAsync(
            writes => writes.UndoAsync(
                WebWrites.NewKey(),
                result.ChangeId!.Value));
        Assert.Equal(before, await _host.ItemJsonAsync(id));
    }
}
