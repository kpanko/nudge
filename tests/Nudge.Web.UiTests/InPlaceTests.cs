using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Components;
using Nudge.Web.Data;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// The inbox and the next actions update in place, on invented data:
/// capture, complete and organize change the list with no page load,
/// each with the Undo bar, and a dropped connection says so and comes
/// back.
/// </summary>
public sealed class InPlaceTests
{
    /// <summary>Set on the page's window; a page load would lose it.
    /// </summary>
    private const string Mark = "() => { window.nudgeNoLoad = true; }";

    private const string Marked = "() => window.nudgeNoLoad === true";

    private static async Task<IPage> OpenAsync(
        IBrowser browser,
        BrowserHost host)
    {
        var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
            });
        return await context.NewPageAsync();
    }

    private static ILocator Row(
        IPage page,
        string title)
    {
        return page.Locator(
            "li.item",
            new PageLocatorOptions { HasText = title });
    }

    /// <summary>The button of that name, or of that name for a named
    /// item: Complete is also the row's "Complete 'Water the ferns'".
    /// </summary>
    private static ILocator Button(
        ILocator scope,
        string name)
    {
        return scope.GetByRole(
            AriaRole.Button,
            new LocatorGetByRoleOptions
            {
                NameRegex = new Regex($"^{Regex.Escape(name)}( '.*')?$"),
            });
    }

    /// <summary>A row's complete button, named for its item.</summary>
    private static ILocator Complete(
        ILocator row,
        string title)
    {
        return row.GetByRole(
            AriaRole.Button,
            new LocatorGetByRoleOptions
            {
                Name = $"Complete '{title}'",
                Exact = true,
            });
    }

    private static async Task<T> ReadAsync<T>(
        BrowserHost host,
        Func<NudgeDbContext, Task<T>> read)
    {
        using var scope = host.Services.CreateScope();
        return await read(
            scope.ServiceProvider.GetRequiredService<NudgeDbContext>());
    }

    private static async Task SeedAsync(
        BrowserHost host,
        params Item[] items)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the in-place test";
        db.Items.AddRange(items);
        await db.SaveChangesAsync();
    }

    [PlaywrightFact]
    public async Task Inbox_CaptureCompleteAndUndo_LoadNoPage()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await InboxDisclosureTests.OpenInboxAsync(page);
        await page.EvaluateAsync(Mark);
        var capture = page.GetByLabel("Capture");
        var notice = page.Locator(".notice");

        await capture.FillAsync("Invented chore");
        await capture.PressAsync("Enter");

        var row = Row(page, "Invented chore");
        await Expect(row).ToHaveCountAsync(1);
        await Expect(notice).ToContainTextAsync("Added 'Invented chore' to the inbox.");
        await Expect(notice).Not.ToContainTextAsync("change");
        await Expect(capture).ToHaveValueAsync("");
        await Expect(capture).ToBeFocusedAsync();

        await Complete(row, "Invented chore").ClickAsync();

        await Expect(row).ToHaveCountAsync(0);
        await Expect(notice)
            .ToContainTextAsync("Completed 'Invented chore'.");

        await Button(notice, "Undo").ClickAsync();

        await Expect(row).ToHaveCountAsync(1);
        await Expect(notice)
            .ToContainTextAsync("Undid: Completed 'Invented chore'.");
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
        var sources = await ReadAsync(
            host,
            db => db.Changes
                .Where(c => c.Source != "seed")
                .Select(c => c.Source)
                .ToListAsync());
        Assert.Equal(["web", "web", "web"], sources);
    }

    [PlaywrightFact]
    public async Task Inbox_RefusedCapture_IsShown_AndKeepsTheTitle()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await InboxDisclosureTests.OpenInboxAsync(page);
        var capture = page.GetByLabel("Capture");

        await capture.FillAsync("   ");
        await capture.PressAsync("Enter");

        await Expect(page.Locator("form.capture .error"))
            .ToContainTextAsync("Title:");
        await Expect(capture).ToHaveValueAsync("   ");
        await Expect(page.Locator(".notice")).ToHaveCountAsync(0);
        Assert.Equal(
            0,
            await ReadAsync(
                host,
                db => db.Items.CountAsync(i => i.State == ItemState.Inbox)));
    }

    // Replaces the form test of the same name in UiOperationTests:
    // processing changes only what the owner changes, and a project
    // and a defer date the item already has are shown, and kept.
    [PlaywrightFact]
    public async Task Process_KeepsTheProjectAndDeferDateItHas()
    {
        await using var host = await BrowserHost.StartAsync();
        var gate = new Item("Fix the gate")
        {
            DeferUntil = new DateOnly(2099, 1, 15),
        };
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
            db.Source = "seed";
            db.Description = "Invented data for the in-place test";
            var garden = new Project("Garden");
            db.Projects.Add(garden);
            gate.Project = garden;
            db.Items.Add(gate);
            await db.SaveChangesAsync();
        }

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await InboxDisclosureTests.OpenInboxAsync(page);
        var row = Row(page, "Fix the gate");

        await Button(row, "Organize").ClickAsync();
        await Expect(row.GetByLabel("List")).ToHaveValueAsync("NextAction");
        await Expect(row.GetByLabel("Project"))
            .ToHaveValueAsync(gate.Project!.Id.ToString());
        await Expect(row.Locator("input[name=deferUntil]"))
            .ToHaveValueAsync("2099-01-15");
        await Button(row, "Process").ClickAsync();

        await Expect(row).ToHaveCountAsync(0);
        await Expect(page.Locator(".notice")).ToContainTextAsync(
            "Moved 'Fix the gate' to Next actions · Garden,"
            + " deferred until Thu 15 Jan 2099.");
        var item = await ReadAsync(
            host,
            db => db.Items
                .AsNoTracking()
                .Include(i => i.Project)
                .SingleAsync(i => i.Id == gate.Id));
        Assert.Equal(ItemState.NextAction, item.State);
        Assert.Equal(gate.Project.Id, item.Project?.Id);
        Assert.Equal(new DateOnly(2099, 1, 15), item.DeferUntil);

        await Button(page.Locator(".notice"), "Undo").ClickAsync();
        await Expect(row).ToHaveCountAsync(1);
    }

    // The first named M1 regression test, from the next actions: a
    // double click on Complete moves a repeating item on by exactly
    // one occurrence. The row is shown again at once, on the next
    // occurrence; the second click must not complete that one too.
    [PlaywrightFact]
    public async Task CompletingARepeatingItem_AdvancesItExactlyOnce()
    {
        await using var host = await BrowserHost.StartAsync();
        var ferns = new Item("Water the ferns") { State = ItemState.NextAction };
        // A Friday after the real today, so the next one is a week on.
        ferns.SetDue(new DateOnly(2099, 1, 2));
        ferns.Repeat(
            RecurrenceRule.Parse("FREQ=WEEKLY;BYDAY=FR"),
            RecurrenceMode.FixedSchedule,
            new DateOnly(2099, 1, 2));
        await SeedAsync(host, ferns);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await page.GotoAsync("/next");
        await BrowserHost.WaitUntilLiveAsync(page);
        var row = Row(page, "Water the ferns");
        var complete = Button(row, "Complete");
        await Expect(complete).ToBeEnabledAsync();

        await complete.DblClickAsync();
        const string Completed =
            "Completed 'Water the ferns'; next on Fri 9 Jan 2099";

        await Expect(page.Locator(".notice")).ToContainTextAsync(Completed);
        await Expect(row).ToContainTextAsync("Fri 9 Jan 2099");
        // Time for a second completion to land, had it been taken.
        await page.WaitForTimeoutAsync(1500);
        var item = await ReadAsync(
            host,
            db => db.Items.AsNoTracking().SingleAsync(i => i.Id == ferns.Id));
        Assert.Equal(new DateOnly(2099, 1, 9), item.DueDate);
        Assert.NotNull(item.Recurrence);
        Assert.Null(item.CompletedAt);
        // Counted by kind, not by words: a second completion would
        // name another next date. Only completions are made here.
        Assert.Equal(
            1,
            await ReadAsync(
                host,
                db => db.Changes.CountAsync(
                    c => c.Source == "web" && c.Undoes == null)));
        Assert.Equal(
            1,
            await ReadAsync(
                host,
                db => db.Completions.CountAsync(c => c.ItemId == ferns.Id)));
    }

    // A double click on Complete completes the row clicked, not the
    // one that moves up into its place.
    [PlaywrightFact]
    public async Task DoubleClickOnComplete_CompletesOneItem()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(
            host,
            Enumerable.Range(1, 6)
                .Select(
                    n => new Item($"Invented {n}")
                    {
                        State = ItemState.NextAction,
                    })
                .ToArray());
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await page.GotoAsync("/next");

        // The second click proves something only if it comes as soon as
        // a double click's does (doubleMs in LiveRow.razor.js). A slow
        // runner may miss it, and the pair is tried again on the next
        // two rows.
        const int Within = 450;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await BrowserHost.WaitUntilLiveAsync(page);
            var rows = page.Locator("li.item");
            var title = (await rows.Nth(0).Locator("a").InnerTextAsync()).Trim();
            var other = (await rows.Nth(1).Locator("a").InnerTextAsync()).Trim();
            var complete = Complete(rows.Nth(0), title);
            await Expect(complete).ToBeEnabledAsync();

            // Two clicks at one spot, as slow as a double click can be
            // (the first write is done by the second), when the row
            // below has moved up into it.
            var box = (await complete.BoundingBoxAsync())!;
            var x = box.X + (box.Width / 2);
            var y = box.Y + (box.Height / 2);
            var clicked = System.Diagnostics.Stopwatch.StartNew();
            await page.Mouse.ClickAsync(x, y);
            await Expect(Row(page, title)).ToHaveCountAsync(0);
            var moved = (await Complete(Row(page, other), other)
                .BoundingBoxAsync())!;
            Assert.True(
                Math.Abs(moved.Y - box.Y) < 1,
                "the other row did not move up under the pointer");
            await page.Mouse.ClickAsync(x, y);
            var late = clicked.ElapsedMilliseconds >= Within;

            // Time for a second write to land, had the click been taken.
            await page.WaitForTimeoutAsync(1500);
            var done = await ReadAsync(
                host,
                db => db.Items
                    .Where(i => i.CompletedAt != null)
                    .Select(i => i.Title)
                    .ToListAsync());
            Assert.Contains(title, done);
            if (!late)
            {
                Assert.DoesNotContain(other, done);
                return;
            }

            await page.ReloadAsync();
        }

        Assert.Fail($"No second click came within {Within} ms in 3 tries.");
    }

    // Items completed one right after another are all completed: a
    // click made while another is being saved, or just after the list
    // was drawn again, is not dropped, and shows at once.
    [PlaywrightFact]
    public async Task CompletingSeveralInARow_CompletesThemAll()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host, Numbered(4));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await page.GotoAsync("/next");
        await BrowserHost.WaitUntilLiveAsync(page);

        host.Saves.Hold();
        await ClickNowAsync(page, "Invented 4");
        await host.Saves.ReachedAsync();
        await ClickNowAsync(page, "Invented 3");
        await Expect(page.Locator("button[data-clicked]"))
            .ToHaveCountAsync(2);
        host.Saves.Release();
        await Expect(Row(page, "Invented 3")).ToHaveCountAsync(0);
        await ClickNowAsync(page, "Invented 2");

        await Expect(Row(page, "Invented 2")).ToHaveCountAsync(0);
        await Expect(Row(page, "Invented 4")).ToHaveCountAsync(0);
        await Expect(Row(page, "Invented 1")).ToHaveCountAsync(1);
        await Expect(page.Locator("button[data-clicked]"))
            .ToHaveCountAsync(0);
    }

    // A click made when the page is drawn but not yet live is kept,
    // shown, and carried out once it is.
    [PlaywrightFact]
    public async Task CompletingBeforeThePageIsLive_IsKept()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host, Numbered(2));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        var clicked = new TaskCompletionSource();
        await page.RouteAsync(
            new Regex("/_framework/blazor\\.web"),
            async route =>
            {
                await clicked.Task;
                await route.ContinueAsync();
            });
        await page.GotoAsync(
            "/next",
            new PageGotoOptions { WaitUntil = WaitUntilState.Commit });
        // The row can be drawn a moment before the script that keeps
        // the click, which is fetched on its own, has run.
        await page.WaitForFunctionAsync("() => window.nudgeCompletes");

        await ClickNowAsync(page, "Invented 2");
        await Expect(page.Locator("button[data-clicked]"))
            .ToHaveCountAsync(1);
        await Expect(page.Locator("[data-live]")).ToHaveCountAsync(0);
        clicked.SetResult();

        await Expect(Row(page, "Invented 2")).ToHaveCountAsync(0);
        await Expect(Row(page, "Invented 1")).ToHaveCountAsync(1);
        await Expect(page.Locator(".notice")).ToContainTextAsync(
            "Completed 'Invented 2'.");
    }

    // A click that a dying connection swallowed is made again when
    // the connection is back, and completes the item once.
    [PlaywrightFact]
    public async Task CompletingAsTheConnectionDrops_IsMadeAgain()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host, Numbered(2));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        var dead = false;
        IWebSocketRoute? circuit = null;
        await page.RouteWebSocketAsync(
            new Regex("/_blazor"),
            socket =>
            {
                circuit ??= socket;
                var first = circuit == socket;
                var server = socket.ConnectToServer();
                socket.OnMessage(
                    frame =>
                    {
                        // Lost on the way, as on a connection that has
                        // died without the browser knowing it.
                        if (first && dead)
                        {
                            return;
                        }

                        if (frame.Binary is { } bytes)
                        {
                            server.Send(bytes);
                        }
                        else
                        {
                            server.Send(frame.Text!);
                        }
                    });
            });
        await page.GotoAsync("/next");
        await BrowserHost.WaitUntilLiveAsync(page);

        dead = true;
        await ClickNowAsync(page, "Invented 2");
        await page.WaitForTimeoutAsync(500);
        await Expect(Row(page, "Invented 2")).ToHaveCountAsync(1);
        await circuit!.CloseAsync();

        await Expect(Row(page, "Invented 2")).ToHaveCountAsync(
            0,
            new LocatorAssertionsToHaveCountOptions { Timeout = 30_000 });
        Assert.Equal(
            1,
            await ReadAsync(host, db => db.Completions.CountAsync()));
    }

    private static Item[] Numbered(int count)
    {
        return Enumerable.Range(1, count)
            .Select(
                n => new Item($"Invented {n}")
                {
                    State = ItemState.NextAction,
                })
            .ToArray();
    }

    /// <summary>Clicks the item's complete button where it is, as a
    /// person does, without waiting for it to be ready.</summary>
    private static async Task ClickNowAsync(
        IPage page,
        string title)
    {
        var box = (await Complete(Row(page, title), title)
            .BoundingBoxAsync())!;
        await page.Mouse.ClickAsync(
            box.X + (box.Width / 2),
            box.Y + (box.Height / 2));
    }

    // A double click on Undo takes the change back once; the bar's
    // own Undo, which takes its place, is not clicked too.
    [PlaywrightFact]
    public async Task DoubleClickOnUndo_UndoesOnce()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host, new Item("Invented errand"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await InboxDisclosureTests.OpenInboxAsync(page);
        var row = Row(page, "Invented errand");
        await Complete(row, "Invented errand").ClickAsync();
        var notice = page.Locator(".notice");
        await Expect(notice)
            .ToContainTextAsync("Completed 'Invented errand'.");
        var undo = Button(notice, "Undo");
        await Expect(undo).ToBeEnabledAsync();

        await undo.DblClickAsync();

        // Time for a second write to land, had the click been taken.
        await page.WaitForTimeoutAsync(1500);
        await Expect(notice)
            .ToContainTextAsync("Undid: Completed 'Invented errand'.");
        await Expect(row).ToHaveCountAsync(1);
        await Expect(undo).ToBeEnabledAsync();
        Assert.Equal(
            1,
            await ReadAsync(
                host,
                db => db.Changes.CountAsync(c => c.Undoes != null)));
    }

    // The bar of a write the page was opened with (from a static page,
    // here a delete from the item's page) gives way to the bar of the
    // first write made in place.
    [PlaywrightFact]
    public async Task NoticeThePageCameWith_GivesWayToTheUndoBar()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented leftover");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await page.GotoAsync($"/items/{item.Id}");
        await Button(page.Locator("main"), "Delete this item").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/inbox\\?change="));
        await Expect(page.Locator(".notice"))
            .ToContainTextAsync("Deleted 'Invented leftover'.");
        await Expect(page.GetByLabel("Capture")).ToBeEnabledAsync();

        await page.GetByLabel("Capture").FillAsync("Invented next thing");
        await page.GetByLabel("Capture").PressAsync("Enter");

        var shown = page.Locator(".notice:visible");
        await Expect(shown).ToHaveCountAsync(1);
        await Expect(shown).ToContainTextAsync("Added 'Invented next thing' to the inbox.");
    }

    // A dropped connection shows the reconnect bar, and the page comes
    // back to work once it returns. The circuit's WebSocket is closed,
    // and its HTTP fallback refused, until then.
    [PlaywrightFact]
    public async Task ConnectionLost_SaysSo_AndComesBack()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        var cut = false;
        IWebSocketRoute? circuit = null;
        var blazor = new Regex("/_blazor");
        await page.RouteWebSocketAsync(
            blazor,
            async socket =>
            {
                if (cut)
                {
                    await socket.CloseAsync();
                    return;
                }

                circuit = socket;
                socket.ConnectToServer();
            });
        await page.RouteAsync(
            blazor,
            async route =>
            {
                if (cut)
                {
                    await route.AbortAsync();
                }
                else
                {
                    await route.ContinueAsync();
                }
            });
        await InboxDisclosureTests.OpenInboxAsync(page);
        var bar = page.Locator("#components-reconnect-modal");
        await Expect(bar).ToBeHiddenAsync();

        cut = true;
        await circuit!.CloseAsync();

        await Expect(bar).ToBeVisibleAsync();
        await Expect(bar).ToContainTextAsync("Reconnecting");

        cut = false;

        await Expect(bar).ToBeHiddenAsync(
            new LocatorAssertionsToBeHiddenOptions { Timeout = 30_000 });
        await page.GetByLabel("Capture").FillAsync("Invented after the gap");
        await page.GetByLabel("Capture").PressAsync("Enter");
        await Expect(Row(page, "Invented after the gap")).ToHaveCountAsync(1);
    }
}
