using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Data;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// The search page in the browser, on invented data: results follow
/// the typing with no Enter and no page load, the address keeps the
/// query without adding to the history, a found item completes with
/// Undo in place, and Search is the first view, on a desktop and in a
/// phone's bottom bar.
/// </summary>
public sealed class SearchTests
{
    private const string Mark = "() => { window.nudgeNoLoad = true; }";

    private const string Marked = "() => window.nudgeNoLoad === true";

    private static readonly Regex Active = new("(^| )active( |$)");

    private static ILocator Rows(IPage page)
    {
        return page.Locator("main li.item > a");
    }

    private static ILocator Box(IPage page)
    {
        return page.GetByRole(
            AriaRole.Searchbox,
            new PageGetByRoleOptions { Name = "Search items" });
    }

    private static ILocator Link(
        ILocator scope,
        string name)
    {
        return scope.GetByRole(
            AriaRole.Link,
            new LocatorGetByRoleOptions { Name = name, Exact = true });
    }

    private static async Task SeedAsync(
        BrowserHost host,
        IEnumerable<Project> projects,
        params Item[] items)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the search test";
        db.Projects.AddRange(projects);
        db.Items.AddRange(items);
        await db.SaveChangesAsync();
    }

    private static async Task<IBrowserContext> ContextAsync(
        IBrowser browser,
        BrowserHost host,
        bool phone = false)
    {
        return await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = phone
                    ? new ViewportSize { Width = 375, Height = 812 }
                    : new ViewportSize { Width = 1280, Height = 800 },
                IsMobile = phone,
                HasTouch = phone,
            });
    }

    [PlaywrightFact]
    public async Task Typing_UpdatesTheResultsAndTheAddress()
    {
        await using var host = await BrowserHost.StartAsync();
        var kitchen = new Project("Repaint the kitchen");
        await SeedAsync(
            host,
            [kitchen],
            new Item("Paint the door") { State = ItemState.NextAction },
            new Item("Paint the fence") { State = ItemState.Someday },
            new Item("Sand it") { Notes = "Before we paint the door." },
            new Item("Oil the hinges") { Project = kitchen });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await ContextAsync(browser, host);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/search");
        await BrowserHost.WaitUntilLiveAsync(page);
        await page.EvaluateAsync(Mark);
        var history = await page.EvaluateAsync<int>("() => history.length");
        var box = Box(page);

        await Expect(box).ToBeFocusedAsync();
        await Expect(Rows(page)).ToHaveCountAsync(0);

        // No Enter: the results come after a pause in the typing.
        await box.PressSequentiallyAsync("pain");
        await Expect(Rows(page)).ToHaveTextAsync(
            ["Paint the door", "Paint the fence", "Sand it"]);
        await Expect(page.Locator("main ul.projects a"))
            .ToHaveTextAsync(["Repaint the kitchen"]);
        await Expect(page).ToHaveURLAsync(new Regex(@"/search\?q=pain$"));

        await box.PressSequentiallyAsync("t door");
        await Expect(Rows(page)).ToHaveTextAsync(
            ["Paint the door", "Sand it"]);
        await Expect(page.Locator("main li.item > a b"))
            .ToHaveTextAsync(["Paint", "door"]);
        await Expect(page.Locator("main ul.projects")).ToHaveCountAsync(0);
        await Expect(page).ToHaveURLAsync(
            new Regex(@"/search\?q=paint%20door$"));

        await box.FillAsync("varnish");
        await Expect(page.Locator("p.empty"))
            .ToHaveTextAsync("No items match 'varnish'.");
        await Expect(page).ToHaveURLAsync(new Regex(@"/search\?q=varnish$"));

        // Emptied, only the box; the address has no query.
        await box.FillAsync("");
        await Expect(page.Locator("p.empty")).ToHaveCountAsync(0);
        await Expect(Rows(page)).ToHaveCountAsync(0);
        await Expect(page).ToHaveURLAsync(new Regex(@"/search$"));

        // The address was replaced, never added to the history.
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
        Assert.Equal(
            history,
            await page.EvaluateAsync<int>("() => history.length"));

        // A reload shows the same results.
        await box.FillAsync("hinges");
        await Expect(Rows(page)).ToHaveTextAsync(["Oil the hinges"]);
        await page.ReloadAsync();
        await BrowserHost.WaitUntilLiveAsync(page);
        await Expect(Box(page)).ToHaveValueAsync("hinges");
        await Expect(Rows(page)).ToHaveTextAsync(["Oil the hinges"]);
        await Expect(page.Locator("main li.item .fact.project"))
            .ToHaveTextAsync(["Repaint the kitchen"]);

        // As does Back to it from another page.
        await Link(page.Locator("nav.views"), "Today").ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Today");
        await page.GoBackAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Search");
        await BrowserHost.WaitUntilLiveAsync(page);
        await Expect(Box(page)).ToHaveValueAsync("hinges");
        await Expect(Rows(page)).ToHaveTextAsync(["Oil the hinges"]);
    }

    [PlaywrightFact]
    public async Task CompletingAResult_RemovesIt_UndoBringsItBack()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(
            host,
            [],
            new Item("Buy masking tape") { State = ItemState.NextAction },
            new Item("Buy brushes") { State = ItemState.NextAction });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await ContextAsync(browser, host);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/search?q=buy");
        await BrowserHost.WaitUntilLiveAsync(page);
        await page.EvaluateAsync(Mark);
        var row = page.Locator(
            "main li.item",
            new PageLocatorOptions { HasText = "Buy masking tape" });
        var complete = row.GetByRole(
            AriaRole.Button,
            new LocatorGetByRoleOptions
            {
                Name = "Complete 'Buy masking tape'",
            });
        var notice = page.Locator(".notice");

        await Expect(complete).ToBeEnabledAsync();
        await complete.ClickAsync();

        await Expect(row).ToHaveCountAsync(0);
        await Expect(Rows(page)).ToHaveTextAsync(["Buy brushes"]);
        await Expect(notice)
            .ToContainTextAsync("Completed 'Buy masking tape'.");

        await notice.GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions { Name = "Undo" })
            .ClickAsync();
        await Expect(Rows(page)).ToHaveTextAsync(
            ["Buy brushes", "Buy masking tape"]);

        // The title opens the item in the dialog over the results.
        await row.GetByRole(AriaRole.Link).ClickAsync();
        var dialog = page.Locator("dialog.item-dialog[open]");
        await Expect(dialog.GetByLabel("Title"))
            .ToHaveValueAsync("Buy masking tape");
        await page.Keyboard.PressAsync("Escape");
        await Expect(dialog).ToHaveCountAsync(0);
        await Expect(page).ToHaveURLAsync(new Regex(@"/search\?q=buy$"));

        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    [PlaywrightFact]
    public async Task Desktop_SearchIsTheFirstView()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await ContextAsync(browser, host);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/today");
        // Today's circuit is up before the click, as in the other
        // navigation tests: a click while it is still starting left
        // the search page static on a slow runner.
        await BrowserHost.WaitUntilLiveAsync(page);

        var first = page.Locator("nav.views > a").First;
        await Expect(first).ToHaveTextAsync("Search");
        await Expect(first).ToBeVisibleAsync();
        await first.ClickAsync();

        await Expect(page.Locator("h1")).ToHaveTextAsync("Search");
        await BrowserHost.WaitUntilLiveAsync(page);
        await Expect(Box(page)).ToBeFocusedAsync();
        await Expect(first).ToHaveClassAsync(Active);
    }

    [PlaywrightFact]
    public async Task Phone_SearchStandsInTheBottomBar_SixFit()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await ContextAsync(
            browser,
            host,
            phone: true);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/today");
        await BrowserHost.WaitUntilLiveAsync(page);

        var bar = page.Locator("nav.views > a, nav.views > button.more");
        await Expect(bar).ToHaveTextAsync(
            [
                new Regex(@"^\s*Search\s*$"),
                new Regex(@"^\s*Today"),
                new Regex(@"^\s*Inbox"),
                new Regex(@"^\s*Next\s*$"),
                new Regex(@"^\s*Projects\s*$"),
                new Regex(@"^\s*More"),
            ]);
        for (var i = 0; i < 6; i++)
        {
            await Expect(bar.Nth(i)).ToBeInViewportAsync(
                new LocatorAssertionsToBeInViewportOptions { Ratio = 1 });
        }

        var problems = await page.EvaluateAsync<string[]>(
            PhoneLayoutTests.Problems);
        Assert.True(problems.Length == 0, string.Join("; ", problems));

        await Link(page.Locator("nav.views"), "Search").ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Search");
        await Expect(page.Locator("nav.views > a.active"))
            .ToHaveTextAsync("Search");
    }
}
