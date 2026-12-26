using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Components;
using Nudge.Web.Data;
using Nudge.Web.Tests;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// The navigation's counts follow the writes made on a page that
/// updates in place, with no page load: a capture, a completion and
/// its Undo on the inbox, a move off the inbox in the item dialog,
/// a completion on Today, and the header's quick-add (a posted form,
/// after which Blazor keeps the live navigation as it was). Invented
/// data, the clock held still.
/// </summary>
public sealed class NavCountTests
{
    private const string Mark = "() => { window.nudgeNoLoad = true; }";

    private const string Marked = "() => window.nudgeNoLoad === true";

    private const string Ferns = "Water the ferns";

    private const string Receipt = "File the invented receipt";

    private static readonly TimeZoneInfo Zone =
        TimeZoneInfo.FindSystemTimeZoneById(NudgeWebFactory.TimeZone);

    private static ILocator CountOf(
        IPage page,
        string href)
    {
        return page.Locator($"nav.views a[href='{href}'] .count");
    }

    private static ILocator Row(
        IPage page,
        string title)
    {
        return page.Locator(
            "main li.item",
            new PageLocatorOptions { HasText = title });
    }

    private static ILocator Named(
        ILocator scope,
        string name)
    {
        return scope.GetByRole(
            AriaRole.Button,
            new LocatorGetByRoleOptions { Name = name, Exact = true });
    }

    /// <summary>One item in the inbox, and a next action due today.
    /// </summary>
    private static async Task SeedAsync(
        BrowserHost host,
        DateOnly today)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the navigation count test";
        db.Items.Add(new Item(Receipt));
        var ferns = new Item(Ferns) { State = ItemState.NextAction };
        ferns.SetDue(today);
        db.Items.Add(ferns);
        await db.SaveChangesAsync();
    }

    private static async Task<(IBrowserContext, IPage)> OpenAsync(
        IBrowser browser,
        BrowserHost host,
        string path)
    {
        var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await BrowserHost.WaitUntilLiveAsync(page);
        await page.EvaluateAsync(Mark);
        return (context, page);
    }

    [PlaywrightFact]
    public async Task Inbox_CountFollowsCaptureCompleteUndoAndTheDialog()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, QuickDates.Today(clock.Now, Zone));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/inbox");
        await using var _ = context;
        var inbox = CountOf(page, "/inbox");
        await Expect(inbox).ToHaveTextAsync("1");
        await Expect(CountOf(page, "/today")).ToHaveTextAsync("1");

        var capture = page.GetByLabel("Capture");
        await capture.FillAsync("Invented chore");
        await capture.PressAsync("Enter");
        await Expect(Row(page, "Invented chore")).ToHaveCountAsync(1);
        await Expect(inbox).ToHaveTextAsync("2");

        await Named(
                Row(page, "Invented chore"),
                "Complete 'Invented chore'")
            .ClickAsync();
        await Expect(Row(page, "Invented chore")).ToHaveCountAsync(0);
        await Expect(inbox).ToHaveTextAsync("1");

        await Named(page.Locator("main > .notice"), "Undo").ClickAsync();
        await Expect(Row(page, "Invented chore")).ToHaveCountAsync(1);
        await Expect(inbox).ToHaveTextAsync("2");

        // A write in the item dialog counts too: both items moved off
        // the inbox leave it with no count.
        foreach (var title in new[] { Receipt, "Invented chore" })
        {
            await Row(page, title).Locator("a").First.ClickAsync();
            var dialog = page.Locator("dialog[open]");
            await Expect(dialog.Locator("[data-live]")).ToHaveCountAsync(1);
            await dialog.Locator("select[name=list]")
                .SelectOptionAsync("NextAction");
            await Expect(Row(page, title)).ToHaveCountAsync(0);
            await Named(dialog, "Close").ClickAsync();
            await Expect(dialog).ToHaveCountAsync(0);
        }

        await Expect(inbox).ToHaveCountAsync(0);
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    [PlaywrightFact]
    public async Task Today_CountFollowsCompleteAndUndo()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, QuickDates.Today(clock.Now, Zone));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/today");
        await using var _ = context;
        var today = CountOf(page, "/today");
        await Expect(today).ToHaveTextAsync("1");

        await Named(Row(page, Ferns), $"Complete '{Ferns}'").ClickAsync();
        await Expect(Row(page, Ferns)).ToHaveCountAsync(0);
        await Expect(today).ToHaveCountAsync(0);

        await Named(page.Locator("main > .notice"), "Undo").ClickAsync();
        await Expect(Row(page, Ferns)).ToHaveCountAsync(1);
        await Expect(today).ToHaveTextAsync("1");
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    // The quick-add posts a form and comes back to Today by enhanced
    // navigation, which keeps the live navigation (and would keep its
    // old counts) rather than take the new page's.
    [PlaywrightFact]
    public async Task QuickAdd_OnToday_CountsTheInbox()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, QuickDates.Today(clock.Now, Zone));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/today");
        await using var _ = context;
        var inbox = CountOf(page, "/inbox");
        await Expect(inbox).ToHaveTextAsync("1");

        var field = page.GetByLabel("Capture to inbox");
        await field.FillAsync("Invented thought");
        await field.PressAsync("Enter");
        await Expect(page.Locator(".notice")).ToContainTextAsync(
            "Added 'Invented thought' to the inbox.");
        await Expect(inbox).ToHaveTextAsync("2");

        await page.Locator(".notice")
            .GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions { Name = "Undo", Exact = true })
            .ClickAsync();
        await Expect(page.Locator(".notice")).ToContainTextAsync("Undid");
        await Expect(inbox).ToHaveTextAsync("1");
    }
}
