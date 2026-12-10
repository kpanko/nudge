using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Components;
using Nudge.Web.Data;
using Nudge.Web.Tests;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// The keyboard shortcuts (wwwroot/shortcuts.js) in the browser, on
/// invented data: moving between rows, completing, dating and opening
/// the row selected, capture, search and the list of shortcuts, and
/// that none of them acts while typing in a field.
/// </summary>
public sealed class ShortcutsTests
{
    private const string Mark = "() => { window.nudgeNoLoad = true; }";

    private const string Marked = "() => window.nudgeNoLoad === true";

    private static ILocator Rows(IPage page)
    {
        return page.Locator("main li.item > a");
    }

    private static async Task SeedAsync(
        BrowserHost host,
        params Item[] items)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the shortcuts test";
        db.Items.AddRange(items);
        await db.SaveChangesAsync();
    }

    private static async Task<Item> ItemAsync(
        BrowserHost host,
        string title)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        return await db.Items.AsNoTracking().SingleAsync(i => i.Title == title);
    }

    private static async Task<IPage> OpenAsync(
        IBrowser browser,
        BrowserHost host,
        string path)
    {
        var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = new ViewportSize { Width = 1280, Height = 800 },
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await BrowserHost.WaitUntilLiveAsync(page);
        return page;
    }

    private static Item Next(string title)
    {
        return new Item(title) { State = ItemState.NextAction };
    }

    [PlaywrightFact]
    public async Task ArrowsAndJK_MoveBetweenRows_EnterOpensTheRow()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(
            host,
            Next("Invented one"),
            Next("Invented two"),
            Next("Invented three"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, "/next");
        await page.EvaluateAsync(Mark);
        var rows = Rows(page);
        await Expect(rows).ToHaveCountAsync(3);

        // Nothing selected: Down takes the first row, Up the last.
        await page.Keyboard.PressAsync("ArrowDown");
        await Expect(rows.Nth(0)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("j");
        await Expect(rows.Nth(1)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await Expect(rows.Nth(2)).ToBeFocusedAsync();
        // The ends of the list wrap, as in Todoist.
        await page.Keyboard.PressAsync("j");
        await Expect(rows.Nth(0)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("k");
        await Expect(rows.Nth(2)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("k");
        await Expect(rows.Nth(1)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowUp");
        await Expect(rows.Nth(0)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowUp");
        await Expect(rows.Nth(2)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await Expect(rows.Nth(0)).ToBeFocusedAsync();

        // Enter opens the row in the item dialog, where the keys are
        // the dialog's; Escape closes it, the row still selected.
        await page.Keyboard.PressAsync("j");
        var title = await rows.Nth(1).TextContentAsync();
        await page.Keyboard.PressAsync("Enter");
        var dialog = page.Locator("dialog.item-dialog[open]");
        await Expect(dialog.GetByLabel("Title")).ToHaveValueAsync(title!);
        await page.Keyboard.PressAsync("j");
        await Expect(dialog).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Escape");
        await Expect(dialog).ToHaveCountAsync(0);
        await Expect(rows.Nth(1)).ToBeFocusedAsync();

        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    [PlaywrightFact]
    public async Task E_CompletesTheRow_AndSelectsTheOneInItsPlace()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(
            host,
            Next("Invented one"),
            Next("Invented two"),
            Next("Invented three"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, "/next");
        await page.EvaluateAsync(Mark);
        var rows = Rows(page);
        await Expect(rows).ToHaveCountAsync(3);
        var titles = await rows.AllTextContentsAsync();

        await page.Keyboard.PressAsync("j");
        await page.Keyboard.PressAsync("j");
        await Expect(rows.Nth(1)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("e");

        await Expect(rows).ToHaveTextAsync([titles[0], titles[2]]);
        await Expect(page.Locator(".notice"))
            .ToContainTextAsync($"Completed '{titles[1]}'.");
        await Expect(rows.Nth(1)).ToBeFocusedAsync();
        Assert.True((await ItemAsync(host, titles[1])).IsCompleted);

        // The last row: the one before takes its place. As with a
        // click, the buttons wait a moment after a write first.
        await Expect(page.Locator("main li.item button.complete").Nth(1))
            .ToBeEnabledAsync();
        await page.Keyboard.PressAsync("e");
        await Expect(rows).ToHaveTextAsync([titles[0]]);
        await Expect(rows.Nth(0)).ToBeFocusedAsync();

        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    [PlaywrightFact]
    public async Task E_OnASlowWrite_StillSelectsTheRowInItsPlace()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(
            host,
            Next("Invented one"),
            Next("Invented two"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, "/next");
        var rows = Rows(page);
        await Expect(rows).ToHaveCountAsync(2);
        var titles = await rows.AllTextContentsAsync();

        await page.Keyboard.PressAsync("j");
        host.Saves.Hold();
        try
        {
            await page.Keyboard.PressAsync("e");
            await host.Saves.ReachedAsync();
            // Longer than any fixed wait the script might give up after.
            await Task.Delay(TimeSpan.FromSeconds(4));
        }
        finally
        {
            host.Saves.Release();
        }

        await Expect(rows).ToHaveTextAsync([titles[1]]);
        await Expect(rows.Nth(0)).ToBeFocusedAsync();
    }

    [PlaywrightFact]
    public async Task E_OnARepeatingItemThatMovesGroup_KeepsItSelected()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(
            NudgeWebFactory.TimeZone);
        var today = QuickDates.Today(clock.Now, zone);
        await using var host = await BrowserHost.StartAsync(clock);
        var ferns = Next("Invented ferns");
        ferns.SetDue(today);
        ferns.Repeat(
            RecurrenceRule.Parse("FREQ=DAILY"),
            RecurrenceMode.FixedSchedule,
            today);
        var other = Next("Invented other");
        other.SetDue(today);
        var later = Next("Invented later");
        later.SetDue(today.AddDays(3));
        await SeedAsync(host, ferns, other, later);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, "/today");
        var row = page.Locator(
            "main li.item > a",
            new PageLocatorOptions { HasText = "Invented ferns" });
        var group = page.Locator(
            "main section.group",
            new PageLocatorOptions
            {
                Has = page.Locator("h2", new PageLocatorOptions
                {
                    HasText = "Next seven days",
                }),
            });

        await row.FocusAsync();
        await page.Keyboard.PressAsync("e");

        // Drawn again in the next seven days, and still the one
        // selected, not the row now where it was.
        await Expect(group.Locator("li.item > a", new LocatorLocatorOptions
            {
                HasText = "Invented ferns",
            }))
            .ToHaveCountAsync(1);
        await Expect(row).ToBeFocusedAsync();
        Assert.Equal(
            today.AddDays(1),
            (await ItemAsync(host, "Invented ferns")).DueDate);
    }

    [PlaywrightFact]
    public async Task T_OpensTheRowsDateMenu_OnItsTypedBox()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host, Next("Invented errand"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, "/next");
        var rows = Rows(page);
        await Expect(rows).ToHaveCountAsync(1);

        await page.Keyboard.PressAsync("j");
        await page.Keyboard.PressAsync("t");
        var menu = page.Locator(".when-menu:popover-open");
        await Expect(menu).ToHaveCountAsync(1);
        var typed = menu.Locator(".picker-typed");
        await Expect(typed).ToBeFocusedAsync();

        // The menu's keys are its own: e is typed, and does not
        // complete the row.
        await page.Keyboard.PressAsync("e");
        await Expect(rows).ToHaveCountAsync(1);
        await Expect(typed).ToHaveValueAsync("e");
        await page.Keyboard.PressAsync("Backspace");
        await page.Keyboard.TypeAsync("today");

        await page.Keyboard.PressAsync("Enter");
        await Expect(menu).ToHaveCountAsync(0);
        await Expect(page.Locator("main li.item .facts"))
            .ToContainTextAsync("Today");
        Assert.NotNull((await ItemAsync(host, "Invented errand")).DueDate);
    }

    [PlaywrightFact]
    public async Task Q_FocusesThePagesCapture_KeysTypedInAFieldAreText()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host, Next("Invented errand"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });

        // The inbox's own capture box, not the header's (it has none).
        var page = await OpenAsync(browser, host, "/inbox");
        var box = page.Locator("main input[data-capture-words]");
        // It is focused as the inbox opens.
        await box.EvaluateAsync("b => b.blur()");
        await Expect(box).Not.ToBeFocusedAsync();
        await page.Keyboard.PressAsync("q");
        await Expect(box).ToBeFocusedAsync();
        await Expect(box).ToHaveValueAsync("");

        // In the box the keys are text, shortcuts or not.
        await page.Keyboard.TypeAsync("q/jket?");
        await Expect(box).ToHaveValueAsync("q/jket?");
        await Expect(page).ToHaveURLAsync(new Regex(@"/inbox$"));
        await Expect(page.Locator("#shortcuts[open]")).ToHaveCountAsync(0);

        // Elsewhere, the header's quick-add.
        var next = await OpenAsync(browser, host, "/next");
        await next.Keyboard.PressAsync("q");
        await Expect(next.Locator("header input[data-capture-words]"))
            .ToBeFocusedAsync();
    }

    [PlaywrightFact]
    public async Task SlashAndCtrlK_GoToSearch()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, "/today");
        var box = page.GetByRole(
            AriaRole.Searchbox,
            new PageGetByRoleOptions { Name = "Search items" });

        await page.Keyboard.PressAsync("/");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Search");
        await BrowserHost.WaitUntilLiveAsync(page);
        await Expect(box).ToBeFocusedAsync();
        await Expect(box).ToHaveValueAsync("");

        // On the search page, back to its box, the query selected.
        await box.FillAsync("paint");
        await page.Locator("h1").ClickAsync();
        await page.Keyboard.PressAsync("Control+k");
        await Expect(box).ToBeFocusedAsync();
        Assert.True(
            await box.EvaluateAsync<bool>(
                "b => b.selectionStart === 0 && b.selectionEnd === b.value.length"),
            "the query is not selected");

        var today = await OpenAsync(browser, host, "/today");
        await today.Keyboard.PressAsync("Control+k");
        await Expect(today.Locator("h1")).ToHaveTextAsync("Search");
    }

    [PlaywrightFact]
    public async Task QuestionMark_AndTheMenu_ListTheShortcuts()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });

        // On a static page too.
        var page = await OpenAsync(browser, host, "/today");
        var list = page.Locator("#shortcuts[open]");
        await page.Keyboard.PressAsync("?");
        await Expect(list).ToHaveCountAsync(1);
        await Expect(list.Locator("h2")).ToHaveTextAsync("Keyboard shortcuts");
        await Expect(list.Locator("dd")).ToHaveTextAsync(
            [
                "Capture",
                "Search",
                "Next item",
                "Previous item",
                "Complete the item",
                "Due date of the item, where it has a date button",
                "Open the item",
                "This list",
            ]);

        // Its keys are its own while it is open.
        await page.Keyboard.PressAsync("/");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Today");
        await page.Keyboard.PressAsync("Escape");
        await Expect(list).ToHaveCountAsync(0);

        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions { Name = "Menu" })
            .ClickAsync();
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions { Name = "Keyboard shortcuts" })
            .ClickAsync();
        await Expect(list).ToHaveCountAsync(1);
        // The menu's item is hidden now: the focus goes to its button.
        await page.Keyboard.PressAsync("Escape");
        await Expect(list).ToHaveCountAsync(0);
        await Expect(page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions { Name = "Menu" }))
            .ToBeFocusedAsync();

        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions { Name = "Menu" })
            .ClickAsync();
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions { Name = "Keyboard shortcuts" })
            .ClickAsync();
        await Expect(list).ToHaveCountAsync(1);
        await list.GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions { Name = "Close" })
            .ClickAsync();
        await Expect(list).ToHaveCountAsync(0);

        var projects = await page.Context.NewPageAsync();
        await projects.GotoAsync("/projects");
        await projects.Keyboard.PressAsync("?");
        await Expect(projects.Locator("#shortcuts[open]")).ToHaveCountAsync(1);
    }
}
