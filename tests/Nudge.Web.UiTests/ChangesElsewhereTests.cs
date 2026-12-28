using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Auth;
using Nudge.Web.Components;
using Nudge.Web.Data;
using Nudge.Web.Tests;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// An open page shows a change made elsewhere, with no page load and
/// nothing done on it: one made through the API, as the phone app
/// does, or in another tab. It never does so at the cost of what the
/// owner is doing: typed text, an open date menu, or a click about to
/// land. Invented data.
/// </summary>
public sealed class ChangesElsewhereTests : IAsyncLifetime
{
    private const string First = "Invented errand one";
    private const string Second = "Invented errand two";
    private const string Third = "Invented errand three";

    private const string Mark = "() => { window.nudgeNoLoad = true; }";
    private const string Marked = "() => window.nudgeNoLoad === true";

    private readonly Dictionary<string, Guid> _ids = [];
    private BrowserHost _host = default!;
    private HttpClient _phone = default!;
    private IPlaywright _playwright = default!;
    private IBrowser _browser = default!;

    // Only when the browser tests are asked for: the facts are
    // skipped otherwise, but this would still run.
    private static bool Skipped =>
        new PlaywrightFactAttribute().Skip is not null;

    public async Task InitializeAsync()
    {
        if (Skipped)
        {
            return;
        }

        _host = await BrowserHost.StartAsync();
        _phone = new HttpClient(
            new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback =
                    HttpClientHandler
                        .DangerousAcceptAnyServerCertificateValidator,
            })
        {
            BaseAddress = new Uri(_host.BaseAddress),
        };
        using (var scope = _host.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<NudgeDbContext>();
            var (token, _) = await ApiTokens.CreateAsync(
                db,
                "invented-phone",
                DateTimeOffset.UtcNow);
            _phone.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", token);

            db.Source = "seed";
            db.Description = "Invented data for the changes elsewhere";
            var today = QuickDates.Today(
                DateTimeOffset.UtcNow,
                TimeZoneInfo.FindSystemTimeZoneById(
                    NudgeWebFactory.TimeZone));
            var project = new Project("Invented project");
            db.Projects.Add(project);
            foreach (var title in new[] { First, Second, Third })
            {
                var item = new Item(title)
                {
                    State = ItemState.NextAction,
                    Project = project,
                };
                item.SetDue(today);
                db.Items.Add(item);
                _ids[title] = item.Id;
            }

            _ids["project"] = project.Id;
            await db.SaveChangesAsync();
        }

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
    }

    public async Task DisposeAsync()
    {
        if (Skipped)
        {
            return;
        }

        await _browser.DisposeAsync();
        _playwright.Dispose();
        _phone.Dispose();
        await _host.DisposeAsync();
    }

    private async Task<IPage> OpenAsync(string path)
    {
        var context = await _browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = _host.BaseAddress,
                IgnoreHTTPSErrors = true,
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await BrowserHost.WaitUntilLiveAsync(page);
        await page.EvaluateAsync(Mark);
        return page;
    }

    private static ILocator Row(
        IPage page,
        string title)
    {
        return page.Locator(
            "main li.item",
            new PageLocatorOptions { HasText = title });
    }

    private static ILocator Complete(
        IPage page,
        string title)
    {
        return Row(page, title).Locator("button.complete");
    }

    private async Task OnPhoneAsync(
        HttpMethod method,
        string path,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Content = body is null ? null : JsonContent.Create(body);
        using var reply = await _phone.SendAsync(request);
        Assert.True(
            reply.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created,
            await reply.Content.ReadAsStringAsync());
    }

    private Task CompleteOnPhoneAsync(string title)
    {
        return OnPhoneAsync(
            HttpMethod.Post,
            $"/api/items/{_ids[title]}/complete");
    }

    private Task RenameOnPhoneAsync(
        string title,
        string to)
    {
        return OnPhoneAsync(
            HttpMethod.Patch,
            $"/api/items/{_ids[title]}",
            new { title = to });
    }

    private async Task<int> CompletedAsync()
    {
        using var scope = _host.Services.CreateScope();
        return await scope.ServiceProvider
            .GetRequiredService<NudgeDbContext>()
            .Completions
            .CountAsync();
    }

    private static async Task AssertNoLoadAsync(IPage page)
    {
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    [PlaywrightTheory]
    [InlineData("/today")]
    [InlineData("/next")]
    [InlineData("/search?q=errand")]
    [InlineData("project")]
    public async Task List_FollowsThePhone(string path)
    {
        var page = await OpenAsync(
            path == "project" ? $"/projects/{_ids["project"]}" : path);
        await Expect(Row(page, First)).ToHaveCountAsync(1);

        await CompleteOnPhoneAsync(First);
        await Expect(Row(page, First)).ToHaveCountAsync(0);

        await RenameOnPhoneAsync(Second, "Invented errand renamed");
        await Expect(Row(page, "Invented errand renamed"))
            .ToHaveCountAsync(1);
        await Expect(Row(page, Third)).ToHaveCountAsync(1);

        // Nothing was done here, so there is nothing here to undo.
        await Expect(page.Locator(".notice")).ToHaveCountAsync(0);
        await AssertNoLoadAsync(page);
    }

    [PlaywrightFact]
    public async Task Inbox_AndTheCounts_FollowThePhone_AndTypingIsKept()
    {
        var page = await OpenAsync("/inbox");
        var capture = page.GetByLabel("Capture");
        await Expect(capture).ToBeFocusedAsync();
        await capture.PressSequentiallyAsync("Half a thou");

        await OnPhoneAsync(
            HttpMethod.Post,
            "/api/items",
            new { title = "Invented milk" });

        await Expect(Row(page, "Invented milk")).ToHaveCountAsync(1);
        await Expect(page.Locator("nav.views a[href='/inbox'] .count"))
            .ToHaveTextAsync("1");
        await Expect(capture).ToHaveValueAsync("Half a thou");
        await Expect(capture).ToBeFocusedAsync();
        await capture.PressSequentiallyAsync("ght");
        await Expect(capture).ToHaveValueAsync("Half a thought");
        await AssertNoLoadAsync(page);
    }

    [PlaywrightFact]
    public async Task AnotherTab_Follows_AndItsUndoToo()
    {
        var here = await OpenAsync("/today");
        var there = await OpenAsync("/next");

        await Complete(here, First).ClickAsync();
        await Expect(Row(there, First)).ToHaveCountAsync(0);

        await here.Locator("main > .notice")
            .GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions { Name = "Undo", Exact = true })
            .ClickAsync();
        await Expect(Row(there, First)).ToHaveCountAsync(1);
        await AssertNoLoadAsync(there);
    }

    [PlaywrightFact]
    public async Task OpenDateMenu_StaysOpen_AndTheListFollowsOnceItCloses()
    {
        var page = await OpenAsync("/today");
        await Row(page, Second).Locator(".when-button").ClickAsync();
        var menu = page.Locator(".when-menu:popover-open");
        await Expect(menu).ToHaveCountAsync(1);

        await CompleteOnPhoneAsync(First);
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        await Expect(menu).ToHaveCountAsync(1);
        await Expect(Row(page, First)).ToHaveCountAsync(1);

        await page.Keyboard.PressAsync("Escape");
        await Expect(menu).ToHaveCountAsync(0);
        await Expect(Row(page, First)).ToHaveCountAsync(0);
    }

    [PlaywrightFact]
    public async Task ItemDialog_FollowsThePhone_ButNotOverUnsavedText()
    {
        var page = await OpenAsync("/today");
        await Row(page, Second).Locator("a").First.ClickAsync();
        var dialog = page.Locator("dialog.item-dialog[open]");
        await Expect(dialog.Locator("[data-live]")).ToHaveCountAsync(1);
        var title = dialog.Locator("[name=title]");
        await Expect(title).ToHaveValueAsync(Second);

        await RenameOnPhoneAsync(Second, "Named on the phone");
        await Expect(title).ToHaveValueAsync("Named on the phone");
        await Expect(dialog).ToHaveCountAsync(1);

        var notes = dialog.Locator("[name=notes]");
        await notes.ClickAsync();
        await notes.PressSequentiallyAsync("Typed here");
        await OnPhoneAsync(
            HttpMethod.Patch,
            $"/api/items/{_ids[Second]}",
            new { notes = "From the phone" });
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        await Expect(notes).ToHaveValueAsync("Typed here");

        // Left, it is saved, as it always was.
        await title.FocusAsync();
        await Expect(dialog.Locator(".notice")).ToHaveCountAsync(1);
        await Expect(notes).ToHaveValueAsync("Typed here");
        await AssertNoLoadAsync(page);
    }

    // The pages whose rows post forms, or are only read.
    [PlaywrightTheory]
    [InlineData("/waiting", "waitingFor")]
    [InlineData("/someday", "someday")]
    [InlineData("/review", "waitingFor")]
    public async Task StaticList_FollowsThePhone(
        string path,
        string list)
    {
        await OnPhoneAsync(
            HttpMethod.Patch,
            $"/api/items/{_ids[First]}",
            new { list });
        var page = await OpenAsync(path);
        await Expect(Row(page, First).First).ToBeVisibleAsync();

        await RenameOnPhoneAsync(First, "Invented errand renamed");
        await Expect(Row(page, "Invented errand renamed").First)
            .ToBeVisibleAsync();

        await CompleteOnPhoneAsync(First);
        await Expect(Row(page, "Invented errand renamed"))
            .ToHaveCountAsync(0);
        await AssertNoLoadAsync(page);
    }

    // Its rows still work once they have been put in anew, and text
    // typed elsewhere on the page is kept.
    [PlaywrightFact]
    public async Task StaticList_WorksAfterItFollowed_AndTypingIsKept()
    {
        foreach (var title in new[] { First, Second })
        {
            await OnPhoneAsync(
                HttpMethod.Patch,
                $"/api/items/{_ids[title]}",
                new { list = "waitingFor" });
        }

        var page = await OpenAsync("/waiting");
        var capture = page.GetByLabel("Capture to inbox");
        await capture.PressSequentiallyAsync("Half a thought");

        await RenameOnPhoneAsync(First, "Invented errand renamed");
        await Expect(Row(page, "Invented errand renamed"))
            .ToHaveCountAsync(1);
        await Expect(capture).ToHaveValueAsync("Half a thought");
        await Expect(capture).ToBeFocusedAsync();

        await Complete(page, Second).ClickAsync();
        await Expect(Row(page, Second)).ToHaveCountAsync(0);
        await Expect(page.Locator(".notice")).ToContainTextAsync(Second);
        Assert.Equal(1, await CompletedAsync());

        // After that enhanced navigation too.
        await CompleteOnPhoneAsync(First);
        await Expect(Row(page, "Invented errand renamed"))
            .ToHaveCountAsync(0);
        await AssertNoLoadAsync(page);
    }

    [PlaywrightFact]
    public async Task Projects_AndChanges_FollowThePhone()
    {
        var projects = await OpenAsync("/projects");
        var changes = await OpenAsync("/changes");
        var name = projects.Locator("main input[name=name]");
        await name.FillAsync("Half a name");

        await OnPhoneAsync(
            HttpMethod.Post,
            "/api/projects",
            new { name = "Invented on the phone" });

        await Expect(projects.Locator("ul.projects"))
            .ToContainTextAsync("Invented on the phone");
        await Expect(name).ToHaveValueAsync("Half a name");
        await Expect(changes.Locator("tbody tr").First)
            .ToContainTextAsync("invented-phone");
        await AssertNoLoadAsync(projects);
        await AssertNoLoadAsync(changes);
    }

    [PlaywrightFact]
    public async Task Notifications_FollowAReminderSnoozedOnThePhone()
    {
        var fireAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await OnPhoneAsync(
            HttpMethod.Post,
            $"/api/items/{_ids[First]}/reminders",
            new { at = fireAt.ToString("yyyy-MM-ddTHH:mm:00Z") });
        var page = await OpenAsync("/notifications");
        await Expect(Row(page, First)).ToContainTextAsync("reminded");

        Guid reminder;
        DateTimeOffset at;
        using (var scope = _host.Services.CreateScope())
        {
            var item = await scope.ServiceProvider
                .GetRequiredService<NudgeDbContext>()
                .Items
                .SingleAsync(i => i.Id == _ids[First]);
            (reminder, at) = (
                item.Reminders.Single().Id,
                item.Reminders.Single().At!.Value);
        }

        await OnPhoneAsync(
            HttpMethod.Post,
            "/api/deliveries",
            new
            {
                deliveries = new[]
                {
                    new
                    {
                        id = Guid.NewGuid(),
                        itemId = _ids[First],
                        reminderId = reminder,
                        fireAt = at,
                        kind = "snoozed",
                        at = DateTimeOffset.UtcNow,
                        until = DateTimeOffset.UtcNow.AddHours(1),
                    },
                },
            });

        await Expect(Row(page, First)).ToContainTextAsync("snoozed until");
        await Expect(page.Locator("main .group h2"))
            .ToHaveTextAsync(["Snoozed"]);
        await AssertNoLoadAsync(page);
    }

    // A laptop that lost its connection for a moment: what changed
    // meanwhile shows once it is back.
    [PlaywrightTheory]
    [InlineData("/today")]
    [InlineData("/waiting")]
    public async Task ChangeWhileTheConnectionIsDown_ShowsOnceItIsBack(
        string path)
    {
        await OnPhoneAsync(
            HttpMethod.Patch,
            $"/api/items/{_ids[First]}",
            new { list = "waitingFor" });
        var context = await _browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = _host.BaseAddress,
                IgnoreHTTPSErrors = true,
            });
        var page = await context.NewPageAsync();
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
            route => cut ? route.AbortAsync() : route.ContinueAsync());
        await page.GotoAsync(path);
        await BrowserHost.WaitUntilLiveAsync(page);
        await page.EvaluateAsync(Mark);
        await Expect(Row(page, First)).ToHaveCountAsync(1);
        var bar = page.Locator("#components-reconnect-modal");

        cut = true;
        await circuit!.CloseAsync();
        await Expect(bar).ToBeVisibleAsync();
        await CompleteOnPhoneAsync(First);
        cut = false;

        await Expect(Row(page, First)).ToHaveCountAsync(
            0,
            new LocatorAssertionsToHaveCountOptions { Timeout = 40_000 });
        await Expect(bar).ToBeHiddenAsync();
        await AssertNoLoadAsync(page);
    }

    [PlaywrightFact]
    public async Task ProjectDeletedElsewhere_IsSaid()
    {
        var page = await OpenAsync($"/projects/{_ids["project"]}");

        await OnPhoneAsync(
            HttpMethod.Delete,
            $"/api/projects/{_ids["project"]}");

        await Expect(page.Locator("main .empty"))
            .ToContainTextAsync("This project is not there any more.");
    }

    // Two changes in a row, as when a phone sends its queue: the second
    // redraw waits until a click meant for the list before the first
    // can no longer land.
    [PlaywrightFact]
    public async Task SecondRedraw_WaitsUntilTheFirstIsSeen()
    {
        var page = await OpenAsync("/today");
        await page.EvaluateAsync(
            """
            () => {
                window.nudgeDrawn = [];
                let rows = document.querySelectorAll('main li.item').length;
                new MutationObserver(() => {
                    const now =
                        document.querySelectorAll('main li.item').length;
                    if (now !== rows) {
                        rows = now;
                        window.nudgeDrawn.push(performance.now());
                    }
                }).observe(document.body, { childList: true, subtree: true });
            }
            """);

        await CompleteOnPhoneAsync(First);
        await Expect(Row(page, First)).ToHaveCountAsync(0);
        await CompleteOnPhoneAsync(Second);
        await Expect(Row(page, Second)).ToHaveCountAsync(0);

        var drawn = await page.EvaluateAsync<double[]>(
            "() => window.nudgeDrawn");
        Assert.Equal(2, drawn.Length);
        Assert.True(
            drawn[1] - drawn[0] >= 400,
            $"drawn again after {drawn[1] - drawn[0]} ms");
    }

    // The row under the pointer goes just as the owner clicks: the
    // click is not taken by the row that moved up. One a moment later
    // is.
    [PlaywrightFact]
    public async Task ClickAsARowMoves_CompletesNothingElse()
    {
        var page = await OpenAsync("/today");
        var titles = await page.Locator("main li.item > a").AllInnerTextsAsync();
        var (gone, moved) = (titles[0].Trim(), titles[1].Trim());
        var box = (await Complete(page, gone).BoundingBoxAsync())!;
        await page.EvaluateAsync(
            """
            ([x, y, before]) => {
                window.nudgeHit = null;
                new MutationObserver((_, observer) => {
                    const rows = document.querySelectorAll('main li.item');
                    if (rows.length >= before) {
                        return;
                    }
                    observer.disconnect();
                    const target = document.elementFromPoint(x, y);
                    window.nudgeHit = target.getAttribute('aria-label');
                    target.dispatchEvent(new MouseEvent('click', {
                        bubbles: true, cancelable: true, detail: 1,
                        clientX: x, clientY: y,
                    }));
                }).observe(document.body, { childList: true, subtree: true });
            }
            """,
            new object[]
            {
                (double)(box.X + (box.Width / 2)),
                (double)(box.Y + (box.Height / 2)),
                titles.Count,
            });

        await CompleteOnPhoneAsync(gone);
        await Expect(Row(page, gone)).ToHaveCountAsync(0);
        Assert.Equal(
            $"Complete '{moved}'",
            await page.EvaluateAsync<string>("() => window.nudgeHit"));
        await Task.Delay(TimeSpan.FromSeconds(1));
        await Expect(Row(page, moved)).ToHaveCountAsync(1);
        Assert.Equal(1, await CompletedAsync());

        await Complete(page, moved).ClickAsync();
        await Expect(Row(page, moved)).ToHaveCountAsync(0);
        Assert.Equal(2, await CompletedAsync());
    }

    // The same on a page whose rows post forms, where the row that
    // moves up has the same title as the one that went.
    [PlaywrightFact]
    public async Task ClickAsATwinMoves_CompletesNothingElse()
    {
        const string twin = "Invented twin";
        foreach (var title in new[] { First, Second })
        {
            await OnPhoneAsync(
                HttpMethod.Patch,
                $"/api/items/{_ids[title]}",
                new { title = twin, list = "waitingFor" });
        }

        var page = await OpenAsync("/waiting");
        await Expect(Row(page, twin)).ToHaveCountAsync(2);
        var link = await Row(page, twin).First.Locator("> a")
            .GetAttributeAsync("href");
        var first = Guid.Parse(link!.Split('/')[^1]);
        var box = (await Complete(page, twin).First.BoundingBoxAsync())!;
        await page.EvaluateAsync(
            """
            ([x, y, before]) => {
                window.nudgeHit = null;
                new MutationObserver((_, observer) => {
                    const rows = document.querySelectorAll('main li.item');
                    if (rows.length >= before) {
                        return;
                    }
                    observer.disconnect();
                    const target = document.elementFromPoint(x, y);
                    window.nudgeHit = target.getAttribute('aria-label');
                    target.dispatchEvent(new MouseEvent('click', {
                        bubbles: true, cancelable: true, detail: 1,
                        clientX: x, clientY: y,
                    }));
                }).observe(document.body, { childList: true, subtree: true });
            }
            """,
            new object[]
            {
                (double)(box.X + (box.Width / 2)),
                (double)(box.Y + (box.Height / 2)),
                await page.Locator("main li.item").CountAsync(),
            });

        await OnPhoneAsync(HttpMethod.Post, $"/api/items/{first}/complete");
        await Expect(Row(page, twin)).ToHaveCountAsync(1);
        Assert.Equal(
            $"Complete '{twin}'",
            await page.EvaluateAsync<string>("() => window.nudgeHit"));
        await Task.Delay(TimeSpan.FromSeconds(1));
        await Expect(Row(page, twin)).ToHaveCountAsync(1);
        Assert.Equal(1, await CompletedAsync());

        await Complete(page, twin).ClickAsync();
        await Expect(Row(page, twin)).ToHaveCountAsync(0);
        Assert.Equal(2, await CompletedAsync());
    }

    // The focus stays on its own item's button, and does not go to
    // another's with the same title, which the next key would press.
    [PlaywrightTheory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task FocusAsATwinGoes_StaysOnItsOwnItem(
        int focused,
        bool stays)
    {
        const string twin = "Invented twin";
        foreach (var title in new[] { First, Second })
        {
            await OnPhoneAsync(
                HttpMethod.Patch,
                $"/api/items/{_ids[title]}",
                new { title = twin, list = "waitingFor" });
        }

        var page = await OpenAsync("/waiting");
        await Expect(Row(page, twin)).ToHaveCountAsync(2);
        var link = await Row(page, twin).First.Locator("> a")
            .GetAttributeAsync("href");
        await Complete(page, twin).Nth(focused).FocusAsync();

        await OnPhoneAsync(
            HttpMethod.Post,
            $"/api/items/{Guid.Parse(link!.Split('/')[^1])}/complete");
        await Expect(Row(page, twin)).ToHaveCountAsync(1);

        await Expect(page.Locator("button.complete:focus"))
            .ToHaveCountAsync(stays ? 1 : 0);
        await AssertNoLoadAsync(page);
    }
}
