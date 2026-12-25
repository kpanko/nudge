using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nudge.Core;
using Nudge.Web.Components;
using Nudge.Web.Data;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// What the Today view shows, on invented items: which items, in
/// which group (Overdue, Today, Next seven days), in what order, and
/// the count by the Today link. The page tests run the app with the
/// clock just before and just after the owner's midnight in New York.
/// </summary>
public sealed class AgendaTests : IAsyncLifetime
{
    /// <summary>Friday 13 November 2026.</summary>
    private static readonly DateOnly Day = new(2026, 11, 13);

    /// <summary>04:30 UTC on the 14th: 23:30 on the 13th in New York.
    /// </summary>
    private static readonly DateTimeOffset LateEvening =
        new(2026, 11, 14, 4, 30, 0, TimeSpan.Zero);

    private readonly WebUiHost _host = new(now: LateEvening);

    public async Task InitializeAsync()
    {
        await _host.SignInAsync();
    }

    public Task DisposeAsync()
    {
        _host.Dispose();
        return Task.CompletedTask;
    }

    private static Item Due(
        string title,
        DateOnly date,
        ItemState state = ItemState.NextAction)
    {
        var item = new Item(title) { State = state };
        item.SetDue(date);
        return item;
    }

    private static List<string> Titles(IEnumerable<Item> items)
    {
        return items.Select(item => item.Title).ToList();
    }

    [Fact]
    public void Groups_ByDueDate_UpToSevenDaysAhead()
    {
        var items = new[]
        {
            Due("Last week", Day.AddDays(-7)),
            Due("Yesterday", Day.AddDays(-1)),
            Due("Today", Day),
            Due("Tomorrow", Day.AddDays(1)),
            Due("Seventh day", Day.AddDays(7)),
            Due("Eighth day", Day.AddDays(8)),
            new Item("No date") { State = ItemState.NextAction },
        };

        var agenda = UiQueries.AgendaOf(items, Day);

        Assert.Equal(["Last week", "Yesterday"], Titles(agenda.Overdue));
        Assert.Equal(["Today"], Titles(agenda.Today));
        Assert.Equal(
            ["Tomorrow", "Seventh day"],
            Titles(agenda.NextSevenDays));
        Assert.Equal(3, agenda.Count);
        Assert.False(agenda.IsEmpty);
    }

    [Fact]
    public void LeavesOut_Completed_Deleted_Someday_AndDeferred()
    {
        var at = new DateTimeOffset(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(
            NudgeWebFactory.TimeZone);
        var completed = Due("Completed", Day);
        completed.Complete(at, zone);
        var deleted = Due("Deleted", Day);
        deleted.Delete(at);
        var someday = Due("Someday", Day, ItemState.Someday);
        var deferred = Due("Deferred to tomorrow", Day.AddDays(-2));
        deferred.DeferUntil = Day.AddDays(1);
        var deferredToToday = Due("Deferred to today", Day.AddDays(-2));
        deferredToToday.DeferUntil = Day;
        var items = new[]
        {
            completed,
            deleted,
            someday,
            deferred,
            deferredToToday,
            Due("Inbox", Day, ItemState.Inbox),
            Due("Waiting", Day, ItemState.WaitingFor),
        };

        var agenda = UiQueries.AgendaOf(items, Day);

        Assert.Equal(["Deferred to today"], Titles(agenda.Overdue));
        Assert.Equal(["Inbox", "Waiting"], Titles(agenda.Today));
        Assert.Empty(agenda.NextSevenDays);
    }

    // A task that can't be done before its day still belongs in the
    // week ahead, for planning; Overdue and Today stay actionable.
    [Fact]
    public void NextSevenDays_KeepsDeferred_ButNotTheCount()
    {
        var onDueDay = Due("Deferred to its due day", Day.AddDays(5));
        onDueDay.DeferUntil = Day.AddDays(5);
        var pastDueDay = Due("Deferred past its due day", Day.AddDays(2));
        pastDueDay.DeferUntil = Day.AddDays(9);
        var beyond = Due("Deferred, due in nine days", Day.AddDays(9));
        beyond.DeferUntil = Day.AddDays(3);
        var today = Due("Deferred, due today", Day);
        today.DeferUntil = Day.AddDays(1);
        var items = new[]
        {
            onDueDay,
            pastDueDay,
            beyond,
            today,
            Due("Not deferred", Day.AddDays(1)),
        };

        var agenda = UiQueries.AgendaOf(items, Day);

        Assert.Empty(agenda.Overdue);
        Assert.Empty(agenda.Today);
        Assert.Equal(
            [
                "Not deferred",
                "Deferred past its due day",
                "Deferred to its due day",
            ],
            Titles(agenda.NextSevenDays));
        Assert.Equal(0, agenda.Count);
        Assert.Equal(Day, agenda.Day);
    }

    [Fact]
    public void Orders_ByDate_Time_Priority_ThenTitle()
    {
        var late = Due("b late", Day);
        late.SetDue(Day, new TimeOnly(17, 0));
        var early = Due("z early", Day);
        early.SetDue(Day, new TimeOnly(8, 0));
        var high = Due("y high", Day);
        high.Priority = Priority.High;
        var low = Due("a low", Day);
        low.Priority = Priority.Low;
        var items = new[]
        {
            Due("c none", Day),
            Due("A none", Day),
            low,
            high,
            late,
            early,
            Due("Two days back", Day.AddDays(-2)),
            Due("One day back", Day.AddDays(-1)),
        };

        var agenda = UiQueries.AgendaOf(items, Day);

        Assert.Equal(
            ["Two days back", "One day back"],
            Titles(agenda.Overdue));
        Assert.Equal(
            ["z early", "b late", "y high", "a low", "A none", "c none"],
            Titles(agenda.Today));
    }

    [Fact]
    public void Empty_WhenNothingIsDueSoon()
    {
        var agenda = UiQueries.AgendaOf(
            [Due("Next month", Day.AddDays(30))],
            Day);

        Assert.True(agenda.IsEmpty);
        Assert.Equal(0, agenda.Count);
    }

    // A date put on a checklist's item is still a date to see, but
    // the count is of tasks.
    [Fact]
    public void Checklist_IsListed_ButNotCounted()
    {
        var groceries = new Project("Groceries") { IsChecklist = true };
        var milk = Due("Milk", Day);
        milk.Project = groceries;
        var eggs = Due("Eggs", Day.AddDays(-1));
        eggs.Project = groceries;

        var both = UiQueries.AgendaOf([milk, eggs, Due("Shop", Day)], Day);
        var alone = UiQueries.AgendaOf([milk], Day);

        Assert.Equal(["Eggs"], Titles(both.Overdue));
        Assert.Equal(["Milk", "Shop"], Titles(both.Today));
        Assert.Equal(1, both.Count);
        Assert.Equal(0, alone.Count);
        Assert.False(alone.IsEmpty);
    }

    // The page and the count read the database; AgendaOf works on
    // every item, completed and deleted ones too. On items of every
    // list, due date, defer date and state, in no project, an
    // ordinary one or a checklist, they agree.
    [Fact]
    public async Task Queries_AgreeWithAgendaOf()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(
            NudgeWebFactory.TimeZone);
        var at = new DateTimeOffset(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);
        int?[] offsets = [null, -9, -1, 0, 1, 6, 7, 8, 30];
        int?[] defers = [null, -1, 0, 1, 7];
        var n = 0;
        Project?[] projects =
        [
            null,
            new Project("Home"),
            new Project("Groceries") { IsChecklist = true },
        ];
        using (var scope = _host.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<NudgeDbContext>();
            db.Source = "seed";
            db.Description = "Invented data for the Today test";
            foreach (var state in Enum.GetValues<ItemState>())
            {
                foreach (var offset in offsets)
                {
                    foreach (var defer in defers)
                    {
                        var item = new Item($"Item {n}") { State = state };
                        if (offset is { } days)
                        {
                            item.SetDue(Day.AddDays(days));
                        }

                        if (defer is { } put)
                        {
                            item.DeferUntil = Day.AddDays(put);
                        }

                        // By the defer dates' rounds, so that each
                        // project meets every fate.
                        item.Project = projects[n / 7 % 3];

                        // Six, not five: prime to the defer dates'
                        // count, so each defer date meets every fate.
                        switch (n++ % 6)
                        {
                            case 3:
                                item.Complete(at, zone);
                                break;
                            case 4:
                                item.Delete(at);
                                break;
                        }

                        db.Items.Add(item);
                    }
                }
            }

            await db.SaveChangesAsync();
        }

        using var read = _host.Services.CreateScope();
        var queries = read.ServiceProvider.GetRequiredService<UiQueries>();
        var all = await read.ServiceProvider
            .GetRequiredService<NudgeDbContext>()
            .Items
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync();
        Assert.Equal(n, all.Count);
        Assert.Equal(Day, queries.Today());
        var expected = UiQueries.AgendaOf(all, Day);

        var agenda = await queries.AgendaAsync();
        var count = await queries.AgendaCountAsync();

        Assert.True(expected.Count > 0 && expected.NextSevenDays.Count > 0);
        Assert.Equal(Ids(expected.Overdue), Ids(agenda.Overdue));
        Assert.Equal(Ids(expected.Today), Ids(agenda.Today));
        Assert.Equal(Ids(expected.NextSevenDays), Ids(agenda.NextSevenDays));
        Assert.Equal(expected.Count, count);
        Assert.True(count < expected.Overdue.Count + expected.Today.Count);
    }

    private static List<Guid> Ids(IEnumerable<Item> items)
    {
        return items.Select(item => item.Id).ToList();
    }

    private Task<Guid> ItemAsync(
        string title,
        string extra)
    {
        return _host.CreateItemAsync(
            "{\"title\":\"" + title + "\"" + extra + "}");
    }

    private async Task<Dictionary<string, List<string>>> GroupsAsync()
    {
        var page = await UiPage.OpenAsync(_host, "/today");
        return page.Document.QuerySelectorAll("section.group")
            .ToDictionary(
                s => s.QuerySelector("h2")!.TextContent.Trim(),
                s => s.QuerySelectorAll("li.item > a")
                    .Select(a => a.TextContent.Trim())
                    .ToList());
    }

    private async Task<string> CountAsync()
    {
        var page = await UiPage.OpenAsync(_host, "/next");
        return string.Join(",", page.Texts("nav.views a .count"));
    }

    // The owner's midnight in New York, not UTC's, moves each item a
    // group along, and brings the eighth day into the seven.
    [Fact]
    public async Task Page_TurnsAtTheOwnersMidnight()
    {
        await ItemAsync(
            "Due on the 13th",
            ""","list":"nextAction","due":{"date":"2026-11-13"}""");
        await ItemAsync(
            "Due on the 14th",
            ""","list":"waitingFor","due":{"date":"2026-11-14"}""");
        await ItemAsync(
            "Due on the 21st",
            ""","list":"nextAction","due":{"date":"2026-11-21"}""");
        var gone = await ItemAsync(
            "Deleted one",
            ""","list":"nextAction","due":{"date":"2026-11-13"}""");
        var (status, _) = await _host.ApiAsync("DELETE", $"/api/items/{gone}");
        Assert.True((int)status < 300, status.ToString());

        var evening = await GroupsAsync();
        Assert.Equal(["Today", "Next seven days"], evening.Keys);
        Assert.Equal(["Due on the 13th"], evening["Today"]);
        Assert.Equal(["Due on the 14th"], evening["Next seven days"]);
        Assert.Equal("1", await CountAsync());

        _host.Factory.Clock!.Now = new DateTimeOffset(
            2026, 11, 14, 5, 1, 0, TimeSpan.Zero);

        var morning = await GroupsAsync();
        Assert.Equal(["Overdue", "Today", "Next seven days"], morning.Keys);
        Assert.Equal(["Due on the 13th"], morning["Overdue"]);
        Assert.Equal(["Due on the 14th"], morning["Today"]);
        Assert.Equal(["Due on the 21st"], morning["Next seven days"]);
        Assert.Equal("2", await CountAsync());

        var page = await UiPage.OpenAsync(_host, "/today");
        var facts = page.Texts("li.item .facts");
        Assert.Contains(facts, f => f.Contains("Waiting for"));
        Assert.DoesNotContain(facts, f => f.Contains("Next action"));
    }

    // A deferred item in the week ahead is drawn dimmed, with no
    // complete button, its facts led by the day it can be done.
    [Fact]
    public async Task Page_DimsDeferred_WithoutCompleteButton()
    {
        await ItemAsync(
            "Collect the points",
            ""","list":"nextAction","due":{"date":"2026-11-18"},"""
                + "\"deferUntil\":\"2026-11-18\"");
        await ItemAsync(
            "Water the plants",
            ""","list":"nextAction","due":{"date":"2026-11-16"}""");

        var page = await UiPage.OpenAsync(_host, "/today");

        var rows = page.Document.QuerySelectorAll("li.item");
        Assert.Equal(2, rows.Length);
        var plain = rows.Single(r => r.TextContent.Contains("Water"));
        var deferred = rows.Single(r => r.TextContent.Contains("points"));
        Assert.False(plain.ClassList.Contains("deferred"));
        Assert.NotNull(plain.QuerySelector("button.complete"));
        Assert.True(deferred.ClassList.Contains("deferred"));
        Assert.Null(deferred.QuerySelector("button.complete"));
        Assert.NotNull(deferred.QuerySelector(".not-yet"));
        Assert.Equal(
            "from Wed 18 Nov",
            deferred.QuerySelector(".facts > .fact")!.TextContent.Trim());
        Assert.DoesNotContain(
            "deferred until",
            deferred.QuerySelector(".facts")!.TextContent);
        Assert.Empty(page.Texts("nav.views a .count"));
    }

    [Fact]
    public async Task Page_HasOneEmptyState_AndNoCount()
    {
        await ItemAsync(
            "Due next month",
            ""","list":"nextAction","due":{"date":"2026-12-20"}""");

        var page = await UiPage.OpenAsync(_host, "/today");

        Assert.Empty(page.Document.QuerySelectorAll("section.group"));
        Assert.Single(page.Texts("p.empty"));
        Assert.Empty(page.Texts("nav.views a .count"));
        Assert.Equal(["Today"], page.Texts("nav.views a[href='/today']"));
    }
}
