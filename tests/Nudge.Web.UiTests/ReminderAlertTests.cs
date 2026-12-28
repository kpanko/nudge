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
/// The reminder alerts (reminders.js) in a real browser: a reminder
/// that came due shows at the top of any page, one that comes due
/// while the page is open shows without a reload, Dismiss and Snooze
/// hold across page loads, and Complete completes the item with
/// Undo. Invented data; the app's clock starts at the real time.
/// </summary>
public sealed class ReminderAlertTests
{
    private const string Call = "Invented call";

    private const string Letter = "Invented letter";

    private const string Old = "Invented old reminder";

    private const string Later = "Invented later reminder";

    private const string Store = "nudge.reminders";

    private static ILocator Alerts(IPage page)
    {
        return page.Locator("#reminder-alerts .reminder-alert");
    }

    private static ILocator AlertFor(
        IPage page,
        string title)
    {
        return page.Locator(
            "#reminder-alerts .reminder-alert",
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

    /// <summary>Open next actions, each with one reminder at a fixed
    /// instant.</summary>
    private static async Task<Dictionary<string, Guid>> SeedAsync(
        BrowserHost host,
        params (string Title, DateTimeOffset At)[] items)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the reminder alert test";
        var ids = new Dictionary<string, Guid>();
        foreach (var (title, at) in items)
        {
            var item = new Item(title) { State = ItemState.NextAction };
            item.AddReminder(Reminder.AtInstant(at));
            db.Items.Add(item);
            ids[title] = item.Id;
        }

        await db.SaveChangesAsync();
        return ids;
    }

    private static async Task<bool> IsCompletedAsync(
        BrowserHost host,
        Guid id)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        var item = await db.Items.AsNoTracking().SingleAsync(i => i.Id == id);
        return item.IsCompleted;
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
        return (context, page);
    }

    /// <summary>A group of the Notifications page.</summary>
    private static ILocator Group(IPage page, string title)
    {
        return page.Locator("main section.group")
            .Filter(new LocatorFilterOptions
            {
                Has = page.GetByRole(
                    AriaRole.Heading,
                    new PageGetByRoleOptions { Name = title, Exact = true }),
            });
    }

    [PlaywrightFact]
    public async Task Alerts_ShowRecentOnes_AndDismissAndSnoozeHold()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(
            host,
            (Call, clock.Now.AddMinutes(-5)),
            (Letter, clock.Now.AddMinutes(-1)),
            // On the Notifications page, but too old to alert.
            (Old, clock.Now.AddDays(-3)),
            (Later, clock.Now.AddDays(1)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/projects");
        await using var _ = context;

        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        await Expect(AlertFor(page, Letter)).ToBeVisibleAsync();
        await Expect(Alerts(page)).ToHaveCountAsync(2);
        await Expect(AlertFor(page, Call).Locator("a"))
            .ToHaveAttributeAsync("href", new System.Text.RegularExpressions
                .Regex("^/items/"));

        await Named(AlertFor(page, Letter), "Dismiss").ClickAsync();
        await Expect(AlertFor(page, Letter)).ToHaveCountAsync(0);

        await AlertFor(page, Call).Locator("summary").ClickAsync();
        await Named(AlertFor(page, Call), "10 minutes").ClickAsync();
        await Expect(Alerts(page)).ToHaveCountAsync(0);

        // Another page, and a reload, show neither. The
        // Notifications page lists them, the snoozed one as snoozed.
        await page.GotoAsync("/notifications");
        await Expect(page.Locator("main li.item")).ToHaveCountAsync(3);
        await Expect(Group(page, "Snoozed")).ToContainTextAsync(Call);
        await Expect(Group(page, "Missed")).ToContainTextAsync(Letter);
        await page.ReloadAsync();
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Expect(Alerts(page)).ToHaveCountAsync(0);

        // Nor does another browser, which hears it from the server.
        var (elsewhere, other) = await OpenAsync(browser, host, "/projects");
        await using var __ = elsewhere;
        await other.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Expect(Alerts(other)).ToHaveCountAsync(0);

        // The snooze over (the server's clock past it, and the end
        // kept here moved into the past), the call comes back, in both;
        // the dismissed letter does not.
        clock.Now = clock.Now.AddMinutes(11);
        await EndSnoozesAsync(page, "1000");
        await page.ReloadAsync();
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        await Expect(Alerts(page)).ToHaveCountAsync(1);
        await other.ReloadAsync();
        await Expect(AlertFor(other, Call)).ToBeVisibleAsync();
        await Expect(Alerts(other)).ToHaveCountAsync(1);
    }

    /// <summary>Moves the end of each snooze kept in the browser to
    /// so many milliseconds ago.</summary>
    private static Task EndSnoozesAsync(
        IPage page,
        string ago)
    {
        return page.EvaluateAsync(
            """
            ([store, ago]) => {
                const state = JSON.parse(localStorage.getItem(store));
                for (const key of Object.keys(state)) {
                    if (state[key].until) {
                        state[key].until = Date.now() - Number(ago);
                    }
                }
                localStorage.setItem(store, JSON.stringify(state));
            }
            """,
            new[] { Store, ago });
    }

    // Back for a day from the end of a snooze picked anywhere, then
    // left to the Notifications page, like any other.
    [PlaywrightFact]
    public async Task AfterASnoozeElsewhere_TheAlertShowsForADay()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        var ids = await SeedAsync(
            host,
            (Call, clock.Now.AddHours(-30)),
            (Letter, clock.Now.AddHours(-30)));
        await SnoozedOnThePhoneAsync(host, ids[Call], clock.Now.AddHours(-1));
        await SnoozedOnThePhoneAsync(host, ids[Letter], clock.Now.AddHours(-25));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/projects");
        await using var _ = context;

        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        await Expect(Alerts(page)).ToHaveCountAsync(1);
    }

    private static async Task SnoozedOnThePhoneAsync(
        BrowserHost host,
        Guid itemId,
        DateTimeOffset until,
        DateTimeOffset? at = null)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        var item = await db.Items.SingleAsync(i => i.Id == itemId);
        var reminder = Assert.Single(item.Reminders);
        db.Deliveries.Add(
            new Delivery(
                Guid.NewGuid(),
                itemId,
                reminder.Id,
                reminder.FireTime(item, TimeZoneInfo.Utc)!.Value,
                DeliveryKind.Snoozed,
                at ?? until.AddHours(-2),
                until,
                "phone",
                at ?? until.AddHours(-2)));
        await db.SaveChangesAsync();
    }

    // The server out of reach, the browser still keeps it, and the
    // page says that the phone was not told.
    [PlaywrightFact]
    public async Task Dismiss_WithNoServer_HoldsHere_AndSaysThePhoneMayRing()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/projects");
        await using var _ = context;
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        await page.RouteAsync(
            "**" + ReminderAlertEndpoints.AnswerPath,
            route => route.AbortAsync());

        await Named(AlertFor(page, Call), "Dismiss").ClickAsync();

        await Expect(Alerts(page)).ToHaveCountAsync(0);
        await Expect(page.Locator("#reminder-alerts .said"))
            .ToContainTextAsync("your phone may still ring");
    }

    // The server still has the dismissal then, and must not hide the
    // alert again, nor keep the phone quiet for longer than it has to.
    [PlaywrightFact]
    public async Task Undo_WithNoServer_IsSentAgain()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "about:blank");
        await using var _ = context;
        await page.Clock.InstallAsync();
        await page.GotoAsync("/projects");
        await page.RunAndWaitForResponseAsync(
            () => Named(AlertFor(page, Call), "Dismiss").ClickAsync(),
            "**" + ReminderAlertEndpoints.AnswerPath);
        await page.RouteAsync(
            "**" + ReminderAlertEndpoints.AnswerPath,
            route => route.AbortAsync());

        var said = page.Locator("#reminder-alerts .said");
        await Named(said, "Undo").ClickAsync();
        await Expect(said).ToContainTextAsync("your phone may stay quiet");
        await RunClockUntilAsync(page, ReminderAlertEndpoints.DuePath);
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        Assert.Equal(1, await AnswersAsync(host));

        await page.UnrouteAsync("**" + ReminderAlertEndpoints.AnswerPath);
        await RunClockUntilAsync(page, ReminderAlertEndpoints.AnswerPath);
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        Assert.Equal(0, await AnswersAsync(host));
    }

    /// <summary>Moves the page's clock on, a minute at a time, until
    /// it has asked the server for this path. Once is not always
    /// enough: the page sets the timer for its next look only after it
    /// has read the last answer, which can be after the clock has
    /// moved.</summary>
    private static Task RunClockUntilAsync(IPage page, string path)
    {
        var answered = page.WaitForResponseAsync("**" + path);
        return RunAsync();

        async Task RunAsync()
        {
            do
            {
                await page.Clock.RunForAsync(61_000);
            }
            while (await Task.WhenAny(answered, Task.Delay(500)) != answered);
            await answered;
        }
    }

    // The server leaves it out while it is snoozed, but the page keeps
    // it for the end.
    [PlaywrightFact]
    public async Task Snooze_ThatEndsWithNoServer_ComesBack()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "about:blank");
        await using var _ = context;
        await page.Clock.InstallAsync();
        await page.GotoAsync("/projects");
        await AlertFor(page, Call).Locator("summary").ClickAsync();
        await page.RunAndWaitForResponseAsync(
            () => Named(AlertFor(page, Call), "10 minutes").ClickAsync(),
            "**" + ReminderAlertEndpoints.AnswerPath);
        await page.RunAndWaitForResponseAsync(
            () => page.Clock.RunForAsync(61_000),
            "**" + ReminderAlertEndpoints.DuePath);
        await Expect(Alerts(page)).ToHaveCountAsync(0);
        await page.RouteAsync(
            "**/reminders/**",
            route => route.AbortAsync());

        await page.Clock.RunForAsync(10 * 60_000);

        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
    }

    // The phone's word is later than the page's, so the page shows the
    // reminder when the phone's snooze ends, not when its own does.
    [PlaywrightFact]
    public async Task ASnooze_GivesWayToAShorterOneOnThePhone()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        var ids = await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "about:blank");
        await using var _ = context;
        await page.Clock.InstallAsync();
        await page.GotoAsync("/projects");
        await AlertFor(page, Call).Locator("summary").ClickAsync();
        await page.RunAndWaitForResponseAsync(
            () => Named(AlertFor(page, Call), "Tomorrow 09:00").ClickAsync(),
            "**" + ReminderAlertEndpoints.AnswerPath);
        await page.RunAndWaitForResponseAsync(
            () => page.Clock.RunForAsync(61_000),
            "**" + ReminderAlertEndpoints.DuePath);
        await Expect(Alerts(page)).ToHaveCountAsync(0);
        await SnoozedOnThePhoneAsync(
            host,
            ids[Call],
            clock.Now.AddMinutes(5),
            clock.Now.AddMinutes(1));

        clock.Now = clock.Now.AddMinutes(6);
        await page.Clock.RunForAsync(61_000);

        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
    }

    private static async Task<int> AnswersAsync(BrowserHost host)
    {
        using var scope = host.Services.CreateScope();
        return await scope.ServiceProvider
            .GetRequiredService<NudgeDbContext>()
            .Deliveries.CountAsync();
    }

    // Each says what it did, and can be taken back; the word goes
    // after a while, and the section with it.
    [PlaywrightFact]
    public async Task DismissAndSnooze_SayWhatTheyDid_AndCanBeUndone()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "about:blank");
        await using var _ = context;
        await page.Clock.InstallAsync();
        await page.GotoAsync("/projects");
        var said = page.Locator("#reminder-alerts .said");
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        await Expect(said).ToBeHiddenAsync();

        await Named(AlertFor(page, Call), "Dismiss").ClickAsync();
        await Expect(Alerts(page)).ToHaveCountAsync(0);
        await Expect(said).ToContainTextAsync(
            $"Dismissed '{Call}'. "
                + "It stays in Notifications, under Missed.");
        await Named(said, "Undo").ClickAsync();
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        await Expect(said).ToBeHiddenAsync();

        await AlertFor(page, Call).Locator("summary").ClickAsync();
        await Named(AlertFor(page, Call), "Tomorrow 09:00").ClickAsync();
        await Expect(Alerts(page)).ToHaveCountAsync(0);
        await Expect(said).ToContainTextAsync(
            $"Snoozed '{Call}' until tomorrow at 09:00.");
        await Named(said, "Undo").ClickAsync();
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();

        await Named(AlertFor(page, Call), "Dismiss").ClickAsync();
        await Expect(said).ToBeVisibleAsync();
        await page.Mouse.MoveAsync(1, 700);
        await page.Clock.RunForAsync(11_000);
        await Expect(page.Locator("#reminder-alerts")).ToBeHiddenAsync();
    }

    // With the browser's storage refused nothing is kept, so the page
    // must not say that it was.
    [PlaywrightFact]
    public async Task Dismiss_WithStorageFull_SaysTheReminderStays()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "about:blank");
        await using var _ = context;
        await context.AddInitScriptAsync(
            "Storage.prototype.setItem = () => { throw new Error('full'); };");
        await page.GotoAsync("/projects");

        await Named(AlertFor(page, Call), "Dismiss").ClickAsync();

        await Expect(page.Locator("#reminder-alerts .said"))
            .ToContainTextAsync("could not keep that");
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
    }

    // An Undo the browser cannot keep says so and stays on offer.
    [PlaywrightFact]
    public async Task Undo_WithStorageFull_SaysSo_AndCanBeTriedAgain()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/projects");
        await using var _ = context;
        var said = page.Locator("#reminder-alerts .said");
        await Named(AlertFor(page, Call), "Dismiss").ClickAsync();
        await Expect(said).ToContainTextAsync("Dismissed");

        await page.EvaluateAsync(
            """
            () => {
                window.kept = Storage.prototype.setItem;
                Storage.prototype.setItem = () => {
                    throw new Error('full');
                };
            }
            """);
        await Named(said, "Undo").ClickAsync();

        await Expect(said).ToContainTextAsync("it was not undone");
        await Expect(AlertFor(page, Call)).ToHaveCountAsync(0);

        await page.EvaluateAsync(
            "() => { Storage.prototype.setItem = window.kept; }");
        await Named(said, "Undo").ClickAsync();

        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        await Expect(said).ToBeHiddenAsync();
    }

    // Undo takes back its own act only, not what another tab has done
    // to the reminder since.
    [PlaywrightFact]
    public async Task Undo_AfterAnotherTabsChange_LeavesThatChange()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/projects");
        await using var _ = context;
        var said = page.Locator("#reminder-alerts .said");
        await Named(AlertFor(page, Call), "Dismiss").ClickAsync();
        await Expect(said).ToContainTextAsync("Dismissed");

        // As the other tab's own dismissal would leave the store.
        await page.EvaluateAsync(
            """
            for (const name of Object.keys(localStorage)) {
                const state = JSON.parse(localStorage[name]);
                for (const kept of Object.values(state)) {
                    if (kept?.act) {
                        kept.act = "another tab's";
                    }
                }
                localStorage[name] = JSON.stringify(state);
            }
            """);
        await Named(said, "Undo").ClickAsync();

        await Expect(said).ToContainTextAsync("changed in another tab");
        await Expect(AlertFor(page, Call)).ToHaveCountAsync(0);
    }

    // Allowed already: nothing offers to turn them on.
    [PlaywrightFact]
    public async Task NotificationsAllowed_AreNotOfferedAgain()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                Permissions = ["notifications"],
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/projects");

        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        await Expect(page.Locator("#reminder-alerts .offer"))
            .ToHaveCountAsync(0);
    }

    /// <summary>Makes the browser one that has not been asked about
    /// notifications, and says yes when asked. (Headless Chromium
    /// answers "denied" without asking.)</summary>
    private const string NotAskedYet =
        """
        (() => {
            let state = "default";
            Object.defineProperty(Notification, "permission", {
                get: () => state,
                configurable: true,
            });
            Notification.requestPermission = async () => {
                state = "granted";
                return state;
            };
        })();
        """;

    [PlaywrightFact]
    public async Task NotificationsNotAskedYet_AreOffered_AndTurnedOn()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "about:blank");
        await using var _ = context;
        await context.AddInitScriptAsync(NotAskedYet);
        await page.GotoAsync("/projects");

        var offer = page.Locator("#reminder-alerts .offer");
        await Expect(offer).ToContainTextAsync("desktop notifications");

        await Named(offer, "Turn on").ClickAsync();

        await Expect(offer).ToHaveCountAsync(0);
        await Expect(page.Locator("#reminder-alerts .said"))
            .ToContainTextAsync("Desktop notifications are on");
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
    }

    [PlaywrightFact]
    public async Task Alert_ComesDueWhileThePageIsOpen()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/today");
        await using var _ = context;
        await BrowserHost.WaitUntilLiveAsync(page);
        // The page times its next look by the browser's real clock, so
        // the reminder must still be ahead of that once the page is
        // up. The host, the browser and the first load of a page are
        // slow to start, so only now, with all three warm, start the
        // app's clock at the real time, seed the reminder a little
        // ahead of it, and load the page again.
        clock.Now = DateTimeOffset.UtcNow;
        var due = clock.Now.AddSeconds(6);
        await SeedAsync(host, (Call, due));
        await page.ReloadAsync();
        await BrowserHost.WaitUntilLiveAsync(page);
        await page.EvaluateAsync("() => { window.nudgeNoLoad = true; }");
        await Expect(Alerts(page)).ToHaveCountAsync(0);

        // The page asks again when the server said the next one is
        // due; by then the server's clock has passed it.
        clock.Now = due.AddSeconds(5);

        await Expect(AlertFor(page, Call)).ToBeVisibleAsync(
            new LocatorAssertionsToBeVisibleOptions { Timeout = 15_000 });
        Assert.True(
            await page.EvaluateAsync<bool>("() => window.nudgeNoLoad === true"),
            "the page loaded again");
    }

    [PlaywrightFact]
    public async Task Complete_CompletesTheItem_AndUndoBringsTheAlertBack()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        var ids = await SeedAsync(host, (Call, clock.Now.AddMinutes(-5)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        // A search, whose words stay in the address it comes back to.
        var (context, page) = await OpenAsync(
            browser,
            host,
            "/search?q=plumber");
        await using var _ = context;

        await Named(AlertFor(page, Call), "Complete").ClickAsync();

        await page.WaitForURLAsync(
            new System.Text.RegularExpressions.Regex(
                @"/search\?q=plumber&change=\d+$"));
        var notice = page.Locator("main > .notice");
        await Expect(notice).ToContainTextAsync(Call);
        await Expect(Alerts(page)).ToHaveCountAsync(0);
        Assert.True(await IsCompletedAsync(host, ids[Call]));

        await Named(notice, "Undo").ClickAsync();

        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        Assert.False(await IsCompletedAsync(host, ids[Call]));
    }

    // The item's occurrence moved on while the alert was up (done in
    // a list, here through the API): the alert's Complete takes the
    // occurrence the last look brought, not the one it was drawn with.
    [PlaywrightFact]
    public async Task Complete_AfterTheOccurrenceMovedOn_CompletesTheNext()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(
            NudgeWebFactory.TimeZone);
        var today = QuickDates.Today(clock.Now, zone);
        Guid id;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<NudgeDbContext>();
            db.Source = "seed";
            db.Description = "Invented data for the reminder alert test";
            var daily = new Item(Call) { State = ItemState.NextAction };
            daily.Repeat(
                RecurrenceRule.Parse("FREQ=DAILY"),
                RecurrenceMode.FixedSchedule,
                today);
            daily.AddReminder(Reminder.AtInstant(clock.Now.AddMinutes(-5)));
            db.Items.Add(daily);
            await db.SaveChangesAsync();
            id = daily.Id;
        }

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/projects");
        await using var _ = context;
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<NudgeDbContext>();
            db.Source = "seed";
            db.Description = "Done elsewhere";
            var item = await db.Items.SingleAsync(i => i.Id == id);
            item.Complete(clock.Now, zone);
            await db.SaveChangesAsync();
        }

        await page.RunAndWaitForResponseAsync(
            () => page.EvaluateAsync(
                "() => document.dispatchEvent("
                + "new Event('visibilitychange'))"),
            response => response.Url.Contains("/reminders/due"));
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        await Named(AlertFor(page, Call), "Complete").ClickAsync();

        await page.WaitForURLAsync(
            new System.Text.RegularExpressions.Regex(@"\?change=\d+$"));
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<NudgeDbContext>();
            var item = await db.Items.AsNoTracking()
                .SingleAsync(i => i.Id == id);
            Assert.Equal(today.AddDays(2), item.DueDate);
        }
    }

    // Another alert dismissed while Complete is under way draws the
    // alerts again: the one being completed stays disabled, and the
    // failure shows on it, not on the one drawn before.
    [PlaywrightFact]
    public async Task Complete_Failing_AfterTheAlertsWereDrawnAgain_SaysSo()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        var ids = await SeedAsync(
            host,
            (Call, clock.Now.AddMinutes(-5)),
            (Letter, clock.Now.AddMinutes(-1)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/projects");
        await using var _ = context;
        await Expect(Alerts(page)).ToHaveCountAsync(2);
        var release = new TaskCompletionSource();
        var held = new TaskCompletionSource();
        await page.RouteAsync(
            "**/reminders/complete",
            async route =>
            {
                held.TrySetResult();
                await release.Task;
                await route.AbortAsync();
            });

        await Named(AlertFor(page, Call), "Complete").ClickAsync();
        await held.Task;
        await Named(AlertFor(page, Letter), "Dismiss").ClickAsync();
        await Expect(AlertFor(page, Letter)).ToHaveCountAsync(0);
        var complete = Named(AlertFor(page, Call), "Complete");
        await Expect(complete).ToBeDisabledAsync();
        release.SetResult();

        await Expect(AlertFor(page, Call).Locator(".error"))
            .ToContainTextAsync("could not be completed");
        await Expect(complete).ToBeEnabledAsync();
        Assert.False(await IsCompletedAsync(host, ids[Call]));
    }

    // Another tab writes back the store from a copy it read before
    // this tab's dismissal: the lock keeps the dismissal waiting until
    // that write is done, so neither change is lost.
    [PlaywrightFact]
    public async Task Dismiss_WhileAnotherTabChangesTheStore_IsKept()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(
            host,
            (Call, clock.Now.AddMinutes(-5)),
            (Letter, clock.Now.AddMinutes(-1)));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, "/projects");
        await using var _ = context;
        await Expect(Alerts(page)).ToHaveCountAsync(2);
        var other = await context.NewPageAsync();
        await other.GotoAsync("/notifications");
        await other.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await other.EvaluateAsync(
            """
            store => new Promise(held => {
                const release = new Promise(r => window.releaseLock = r);
                navigator.locks.request(store, async () => {
                    const state =
                        JSON.parse(localStorage.getItem(store)) ?? {};
                    held();
                    await release;
                    state["invented-other"] = {
                        dismissed: true,
                        at: Date.now(),
                    };
                    localStorage.setItem(store, JSON.stringify(state));
                });
            })
            """,
            Store);

        await Named(AlertFor(page, Letter), "Dismiss").ClickAsync();
        await other.EvaluateAsync("() => window.releaseLock()");

        await Expect(AlertFor(page, Letter)).ToHaveCountAsync(0);
        await page.ReloadAsync();
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Expect(AlertFor(page, Call)).ToBeVisibleAsync();
        await Expect(AlertFor(page, Letter)).ToHaveCountAsync(0);
        Assert.True(await page.EvaluateAsync<bool>(
            "store => 'invented-other' in JSON.parse(localStorage"
                + ".getItem(store))",
            Store));
    }
}
