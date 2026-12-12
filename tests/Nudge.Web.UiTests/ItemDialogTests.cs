using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Data;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// The item dialog over a list (ItemDialog), on invented data: a
/// plain click on a row's title opens it with no page load, at the
/// list's address with #item-&lt;id&gt;; Escape, Back and Close close it
/// with what was typed saved; the arrows step through the list; a
/// reload opens it again; deleting closes it, and the list's Undo bar
/// takes the change back.
/// </summary>
public sealed class ItemDialogTests
{
    /// <summary>Set on the page's window; a page load would lose it.
    /// </summary>
    private const string Mark = "() => { window.nudgeNoLoad = true; }";

    private const string Marked = "() => window.nudgeNoLoad === true";

    private static readonly string[] Titles =
    [
        "Invented errand one",
        "Invented errand two",
        "Invented errand three",
    ];

    private static async Task<(IBrowserContext Context, IPage Page)> OpenAsync(
        IBrowser browser,
        BrowserHost host,
        int width = 1280)
    {
        var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = new ViewportSize
                {
                    Width = width,
                    Height = width < 600 ? 812 : 900,
                },
            });
        return (context, await context.NewPageAsync());
    }

    /// <summary>Three invented inbox items; their ids by title.
    /// </summary>
    private static async Task<Dictionary<string, Guid>> SeedAsync(
        BrowserHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the item dialog test";
        var items = Titles.Select(title => new Item(title)).ToList();
        db.Items.AddRange(items);
        await db.SaveChangesAsync();
        return items.ToDictionary(item => item.Title, item => item.Id);
    }

    private static async Task<string?> StoredTitleAsync(
        BrowserHost host,
        Guid id)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        return await db.Items
            .Where(item => item.Id == id)
            .Select(item => item.Title)
            .SingleOrDefaultAsync();
    }

    private static ILocator Links(IPage page)
    {
        return page.Locator("main li.item > a");
    }

    private static ILocator Link(
        IPage page,
        string title)
    {
        return Links(page).GetByText(title, new LocatorGetByTextOptions { Exact = true });
    }

    private static ILocator Dialog(IPage page)
    {
        return page.Locator("dialog[open]");
    }

    private static ILocator Title(IPage page)
    {
        return Dialog(page).GetByLabel(
            "Title",
            new LocatorGetByLabelOptions { Exact = true });
    }

    private static ILocator Button(
        ILocator scope,
        string name)
    {
        return scope.GetByRole(
            AriaRole.Button,
            new LocatorGetByRoleOptions { Name = name, Exact = true });
    }

    /// <summary>The list's own Undo bar, not the dialog's.</summary>
    private static ILocator ListNotice(IPage page)
    {
        return page.Locator("main > .notice.in-place");
    }

    /// <summary>Opens the inbox, live, marked against page loads, and
    /// returns its rows' titles in order.</summary>
    private static async Task<IReadOnlyList<string>> OpenInboxAsync(IPage page)
    {
        await InboxDisclosureTests.OpenInboxAsync(page);
        await Expect(Links(page)).ToHaveCountAsync(Titles.Length);
        await page.EvaluateAsync(Mark);
        return await Links(page).AllTextContentsAsync();
    }

    /// <summary>The dialog is open on this item, its editor live.
    /// </summary>
    private static async Task ExpectShowingAsync(
        IPage page,
        string title,
        Guid id)
    {
        await Expect(Dialog(page)).ToHaveCountAsync(1);
        await Expect(Dialog(page).Locator("[data-live]")).ToHaveCountAsync(1);
        await Expect(Title(page)).ToHaveValueAsync(title);
        await Expect(page).ToHaveURLAsync(
            new Regex($"/inbox#item-{id}$"));
    }

    private static async Task ExpectClosedAsync(IPage page)
    {
        await Expect(Dialog(page)).ToHaveCountAsync(0);
        await Expect(page).ToHaveURLAsync(new Regex("/inbox$"));
        Assert.True(await page.EvaluateAsync<bool>(Marked));
    }

    [PlaywrightFact]
    public async Task Title_OpensTheDialog_AndEscapeSavesWhatWasTypedAndCloses()
    {
        await using var host = await BrowserHost.StartAsync();
        var ids = await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;
        var order = await OpenInboxAsync(page);
        var second = order[1];

        await Links(page).Nth(1).ClickAsync();

        await ExpectShowingAsync(page, second, ids[second]);
        await Expect(Dialog(page)).ToBeFocusedAsync();
        await Expect(Dialog(page).Locator(".position"))
            .ToHaveTextAsync($"2 of {Titles.Length}");
        await Expect(Dialog(page).Locator(".crumb")).ToHaveTextAsync("Inbox");
        Assert.True(await page.EvaluateAsync<bool>(Marked));

        // Typed, never left: Escape saves it before closing.
        await Title(page).FillAsync("Invented errand renamed");
        await page.Keyboard.PressAsync("Escape");

        await ExpectClosedAsync(page);
        await Expect(Link(page, "Invented errand renamed")).ToHaveCountAsync(1);
        await Expect(Link(page, "Invented errand renamed")).ToBeFocusedAsync();
        await Expect(ListNotice(page)).ToContainTextAsync(
            $"Renamed '{second}' to 'Invented errand renamed'.");
        Assert.Equal(
            "Invented errand renamed",
            await StoredTitleAsync(host, ids[second]));

        // The list's Undo bar takes it back.
        await Button(ListNotice(page), "Undo").ClickAsync();
        await Expect(Link(page, second)).ToHaveCountAsync(1);
    }

    // Found in CI: Back at once after a click on another view, and the
    // other page's dialog asked to be attached after that page had
    // gone. The script threw, which ended the circuit, so the page
    // Back brought never came live.
    [PlaywrightFact]
    public async Task AttachForADialogThatHasGone_IsIgnored()
    {
        await using var host = await BrowserHost.StartAsync();
        var ids = await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;
        var order = await OpenInboxAsync(page);

        // As Blazor sends it: an element reference no longer in the
        // page arrives as null.
        Assert.Null(await page.EvaluateAsync<string?>(
            "() => nudgeItemDialog.attach(null, null, 'gone')"));

        // The page's own dialog is still the one attached.
        await Links(page).Nth(0).ClickAsync();
        await ExpectShowingAsync(page, order[0], ids[order[0]]);
        Assert.DoesNotContain(
            host.Log.Lines,
            line => line.Contains("Unhandled exception"));
    }

    [PlaywrightFact]
    public async Task Arrows_StepThroughTheList_AndFollowAnItemThatLeaves()
    {
        await using var host = await BrowserHost.StartAsync();
        var ids = await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;
        var order = await OpenInboxAsync(page);
        var previous = Button(Dialog(page), "Previous item");
        var next = Button(Dialog(page), "Next item");

        await Links(page).Nth(0).ClickAsync();
        await ExpectShowingAsync(page, order[0], ids[order[0]]);
        await Expect(previous).ToBeDisabledAsync();

        await next.ClickAsync();
        await ExpectShowingAsync(page, order[1], ids[order[1]]);
        await Expect(Dialog(page).Locator(".position")).ToHaveTextAsync("2 of 3");

        // Processed off the inbox: the dialog stays on it, and the
        // arrows step from the place it left.
        await Dialog(page).Locator("select[name=list]").SelectOptionAsync("NextAction");
        await Expect(Links(page)).ToHaveCountAsync(2);
        await Expect(Dialog(page).Locator(".position")).ToHaveCountAsync(0);
        await Expect(Title(page)).ToHaveValueAsync(order[1]);

        await next.ClickAsync();
        await ExpectShowingAsync(page, order[2], ids[order[2]]);
        await Expect(Dialog(page).Locator(".position")).ToHaveTextAsync("2 of 2");
        await Expect(next).ToBeDisabledAsync();

        await previous.ClickAsync();
        await ExpectShowingAsync(page, order[0], ids[order[0]]);

        await Button(Dialog(page), "Close").ClickAsync();
        await ExpectClosedAsync(page);
        await Expect(ListNotice(page)).ToContainTextAsync(
            $"Moved '{order[1]}' to Next actions.");

        // Back now leaves the inbox's one entry, not a dialog's.
        await page.GoBackAsync();
        await Expect(page).Not.ToHaveURLAsync(new Regex("/inbox"));
    }

    [PlaywrightFact]
    public async Task BackForwardAndReload_FollowTheAddress()
    {
        await using var host = await BrowserHost.StartAsync();
        var ids = await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;
        var order = await OpenInboxAsync(page);
        var third = order[2];

        await Links(page).Nth(2).ClickAsync();
        await ExpectShowingAsync(page, third, ids[third]);

        // Typed, then Back: saved, and the list is not loaded again.
        await Title(page).FillAsync("Invented errand moved on");
        await page.GoBackAsync();
        await ExpectClosedAsync(page);
        await Expect(Link(page, "Invented errand moved on")).ToHaveCountAsync(1);

        await page.GoForwardAsync();
        await ExpectShowingAsync(page, "Invented errand moved on", ids[third]);
        Assert.True(await page.EvaluateAsync<bool>(Marked));

        // A reload opens it again over the list.
        // The list's marker: the dialog's editor has one too.
        await page.ReloadAsync();
        await page.Locator("main > [data-live]").WaitForAsync(
            new LocatorWaitForOptions { State = WaitForSelectorState.Attached });
        await ExpectShowingAsync(page, "Invented errand moved on", ids[third]);
        await Expect(Links(page)).ToHaveCountAsync(Titles.Length);

        // Opened by the address: closing leaves the list's address.
        await page.EvaluateAsync(Mark);
        await page.Keyboard.PressAsync("Escape");
        await ExpectClosedAsync(page);
    }

    [PlaywrightFact]
    public async Task Delete_ClosesTheDialog_AndTheListUndoesIt()
    {
        await using var host = await BrowserHost.StartAsync();
        var ids = await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;
        var order = await OpenInboxAsync(page);
        var first = order[0];

        await Links(page).Nth(0).ClickAsync();
        await ExpectShowingAsync(page, first, ids[first]);
        await Button(Dialog(page), "Delete this item").ClickAsync();

        await ExpectClosedAsync(page);
        await Expect(Links(page)).ToHaveCountAsync(Titles.Length - 1);
        await Expect(ListNotice(page)).ToContainTextAsync($"Deleted '{first}'");

        await Button(ListNotice(page), "Undo").ClickAsync();
        await Expect(Links(page)).ToHaveCountAsync(Titles.Length);
        Assert.Equal(first, await StoredTitleAsync(host, ids[first]));
    }

    [PlaywrightFact]
    public async Task ModifiedClick_OpensTheItemsPage()
    {
        await using var host = await BrowserHost.StartAsync();
        var ids = await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;

        // Now and then in CI the new tab never comes, and it has not
        // been seen anywhere else: a failure keeps a trace, the
        // console and the server's log in playwright-artifacts, which
        // CI uploads, to show why.
        await context.Tracing.StartAsync(
            new TracingStartOptions { Screenshots = true, Snapshots = true });
        // Filled from Playwright's own thread, as the test runs.
        var console = new ConcurrentQueue<string>();
        page.Console += (_, message) =>
            console.Enqueue($"{DateTimeOffset.UtcNow:O} {message.Type}: {message.Text}");
        page.PageError += (_, error) =>
            console.Enqueue($"{DateTimeOffset.UtcNow:O} pageerror: {error}");
        try
        {
            var order = await OpenInboxAsync(page);

            var tab = await context.RunAndWaitForPageAsync(
                () => Links(page).Nth(0).ClickAsync(
                    new LocatorClickOptions
                    {
                        Modifiers = [KeyboardModifier.ControlOrMeta],
                    }));

            await Expect(tab).ToHaveURLAsync(
                new Regex($"/items/{ids[order[0]]}$"));
            await Expect(Dialog(page)).ToHaveCountAsync(0);
            await Expect(page).ToHaveURLAsync(new Regex("/inbox$"));
            await context.Tracing.StopAsync();
        }
        catch
        {
            var artifacts = Path.Combine(
                AppContext.BaseDirectory,
                "playwright-artifacts");
            Directory.CreateDirectory(artifacts);
            File.WriteAllLines(
                Path.Combine(artifacts, "modified-click-console.txt"),
                console.ToArray());
            File.WriteAllLines(
                Path.Combine(artifacts, "modified-click-server-log.txt"),
                host.Log.Lines);
            try
            {
                await context.Tracing.StopAsync(
                    new TracingStopOptions
                    {
                        Path = Path.Combine(
                            artifacts,
                            "modified-click-trace.zip"),
                    });
            }
            catch (PlaywrightException)
            {
                // The test's own failure is what matters.
            }

            throw;
        }
    }

    [PlaywrightFact]
    public async Task Dialog_FitsAPhone_WithItsFoldsOpen()
    {
        await using var host = await BrowserHost.StartAsync();
        await PhoneLayoutTests.SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host, width: 375);
        await using var _ = context;
        await page.GotoAsync("/next");
        await BrowserHost.WaitUntilLiveAsync(page);

        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Call the dentist to move the check-up",
                })
            .First
            .ClickAsync();
        await Expect(Dialog(page).Locator("[data-live]")).ToHaveCountAsync(1);
        var folds = Dialog(page).Locator(".fold > details > summary");
        await Expect(folds).ToHaveCountAsync(3);
        await Expect(Dialog(page).Locator(".fold summary .sum").Last)
            .ToHaveTextAsync("1 reminder");
        for (var i = 0; i < 3; i++)
        {
            await folds.Nth(i).ClickAsync();
        }

        await Expect(Dialog(page).GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions { Name = "Add reminder" }))
            .ToBeVisibleAsync();
        var problems = await page.EvaluateAsync<string[]>(
            PhoneLayoutTests.Problems);
        Assert.True(problems.Length == 0, string.Join("; ", problems));
        var box = await Dialog(page).BoundingBoxAsync();
        Assert.NotNull(box);
        Assert.Equal(375, box.Width, 1);
    }
    private static ILocator Nav(
        IPage page,
        string name)
    {
        return page.GetByRole(AriaRole.Navigation).GetByRole(
            AriaRole.Link,
            new LocatorGetByRoleOptions { Name = name, Exact = true });
    }

    /// <summary>Goes to Changes, through the header's menu.</summary>
    private static async Task ChangesAsync(IPage page)
    {
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions { Name = "Menu", Exact = true })
            .ClickAsync();
        await page.Locator("#account-menu")
            .GetByRole(
                AriaRole.Link,
                new LocatorGetByRoleOptions { Name = "Changes", Exact = true })
            .ClickAsync();
    }

    // Review finding: a dialog that had gone kept the list's address,
    // and Back from another page to the list was swallowed.
    [PlaywrightFact]
    public async Task BackFromAnotherPage_ShowsTheList()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;
        await OpenInboxAsync(page);

        await ChangesAsync(page);
        await Expect(page.Locator("h1")).ToHaveTextAsync("Changes");
        await page.GoBackAsync();

        await Expect(page).ToHaveURLAsync(new Regex("/inbox$"));
        await Expect(page.Locator("h1")).ToHaveTextAsync("Inbox");
    }

    // Review finding: a Back while another page was still loading
    // was taken as the dialog's, and that page loaded under the list's
    // address.
    [PlaywrightFact]
    public async Task BackDuringASlowNavigation_ShowsTheList()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;
        await OpenInboxAsync(page);
        await page.RouteAsync(
            "**/changes",
            async route =>
            {
                await Task.Delay(1500);
                await route.ContinueAsync();
            });

        await ChangesAsync(page);
        await Expect(page).ToHaveURLAsync(new Regex("/changes$"));
        await page.EvaluateAsync("() => history.back()");

        await Expect(page).ToHaveURLAsync(new Regex("/inbox$"));
        await page.WaitForTimeoutAsync(2500);
        await Expect(page.Locator("h1")).ToHaveTextAsync("Inbox");
    }

    // Review finding: a double click on a title replaced the list's
    // history entry instead of adding the dialog's.
    [PlaywrightFact]
    public async Task DoubleClick_ThenBack_ClosesTheDialog()
    {
        await using var host = await BrowserHost.StartAsync();
        var ids = await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;
        var order = await OpenInboxAsync(page);
        var before = await page.EvaluateAsync<int>("() => history.length");

        await Links(page).Nth(1).DblClickAsync();
        await ExpectShowingAsync(page, order[1], ids[order[1]]);
        Assert.Equal(
            before + 1,
            await page.EvaluateAsync<int>("() => history.length"));

        await page.GoBackAsync();
        await ExpectClosedAsync(page);
    }

    // Review finding: the list's address was kept from when the page
    // went live, so after a static form's ?change= the dialog's Back
    // loaded the page again and left the dialog open.
    [PlaywrightFact]
    public async Task AfterAStaticForm_BackAndEscapeKeepTheListsAddress()
    {
        await using var host = await BrowserHost.StartAsync();
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
            db.Source = "seed";
            db.Description = "Invented data for the item dialog test";
            db.Items.Add(new Item("Invented next one") { State = ItemState.NextAction });
            db.Items.Add(new Item("Invented next two") { State = ItemState.NextAction });
            await db.SaveChangesAsync();
        }

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;
        await page.GotoAsync("/next");
        await BrowserHost.WaitUntilLiveAsync(page);
        await page.GetByLabel("New context").FillAsync("phone");
        await Button(page.Locator("main"), "Add context").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex(@"/next\?change=\d+$"));
        var list = page.Url;
        await page.EvaluateAsync(Mark);

        await Links(page).First.ClickAsync();
        await Expect(Dialog(page).Locator("[data-live]")).ToHaveCountAsync(1);
        await Expect(page).ToHaveURLAsync(new Regex(@"/next\?change=\d+#item-"));

        await page.GoBackAsync();
        await Expect(Dialog(page)).ToHaveCountAsync(0);
        Assert.Equal(list, page.Url);
        Assert.True(await page.EvaluateAsync<bool>(Marked));

        await Links(page).First.ClickAsync();
        await Expect(Dialog(page).Locator("[data-live]")).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Escape");
        await Expect(Dialog(page)).ToHaveCountAsync(0);
        await Expect(page).ToHaveURLAsync(list);
        Assert.True(await page.EvaluateAsync<bool>(Marked));
    }

    // Review finding: with the connection lost, the modal dialog
    // covered the banner and its Reload, and could not be closed. The
    // circuit's WebSocket is closed, and its fallback refused, as in
    // InPlaceTests.ConnectionLost_SaysSo_AndComesBack.
    [PlaywrightFact]
    public async Task LostConnection_ClosesTheDialog_ToShowTheBanner()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(browser, host);
        await using var _ = context;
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
        await OpenInboxAsync(page);
        await Links(page).First.ClickAsync();
        await Expect(Dialog(page).Locator("[data-live]")).ToHaveCountAsync(1);

        cut = true;
        await circuit!.CloseAsync();

        var bar = page.Locator("#components-reconnect-modal");
        await Expect(bar).ToBeVisibleAsync();
        await Expect(Dialog(page)).ToHaveCountAsync(0);
    }
}
