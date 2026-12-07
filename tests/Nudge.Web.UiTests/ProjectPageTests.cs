using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Data;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// A project's page updates in place, on invented data: its capture
/// files into the project, and complete, Undo and the item dialog
/// work with no page load, as on the inbox and next actions.
/// </summary>
public sealed class ProjectPageTests
{
    private const string Mark = "() => { window.nudgeNoLoad = true; }";

    private const string Marked = "() => window.nudgeNoLoad === true";

    private static ILocator Row(
        IPage page,
        string title)
    {
        return page.Locator(
            "main li.item",
            new PageLocatorOptions { HasText = title });
    }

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
        IEnumerable<Project> projects,
        params Item[] items)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the project page test";
        db.Projects.AddRange(projects);
        db.Items.AddRange(items);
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
    public async Task CaptureCompleteUndoAndTheDialog_LoadNoPage()
    {
        await using var host = await BrowserHost.StartAsync();
        var kitchen = new Project("Repaint the kitchen");
        var tape = new Item("Buy masking tape")
        {
            State = ItemState.NextAction,
            Project = kitchen,
        };
        await SeedAsync(host, [kitchen], tape);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(
            browser,
            host,
            $"/projects/{kitchen.Id}");
        await using var _ = context;
        var capture = page.GetByLabel("New item");
        var notice = page.Locator(".notice");

        // Not focused on arrival: the page is for looking over.
        await Expect(capture).Not.ToBeFocusedAsync();
        await capture.FillAsync("Sand the door");
        await capture.PressAsync("Enter");

        var row = Row(page, "Sand the door");
        await Expect(row).ToHaveCountAsync(1);
        await Expect(notice).ToContainTextAsync("Create item.");
        await Expect(capture).ToHaveValueAsync("");
        // Filed into the project as a next action; no row names the
        // project.
        await Expect(page.Locator("main section.group > h2"))
            .ToHaveTextAsync(["Next action"]);
        await Expect(page.Locator("main li.item .fact.project"))
            .ToHaveCountAsync(0);
        var added = await ReadAsync(
            host,
            db => db.Items.AsNoTracking()
                .Include(i => i.Project)
                .SingleAsync(i => i.Title == "Sand the door"));
        Assert.Equal(ItemState.NextAction, added.State);
        Assert.Equal(kitchen.Id, added.Project!.Id);

        var tapeRow = Row(page, "Buy masking tape");
        var complete = Button(tapeRow, "Complete");
        await Expect(complete).ToBeEnabledAsync();
        await complete.ClickAsync();
        await Expect(tapeRow).ToHaveCountAsync(0);
        await Expect(notice)
            .ToContainTextAsync("Completed 'Buy masking tape'.");

        await Button(notice, "Undo").ClickAsync();
        await Expect(tapeRow).ToHaveCountAsync(1);

        // The title opens the item in a dialog over the list.
        await tapeRow.GetByRole(AriaRole.Link).ClickAsync();
        var dialog = page.Locator("dialog.item-dialog[open]");
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.GetByLabel("Title"))
            .ToHaveValueAsync("Buy masking tape");
        await page.Keyboard.PressAsync("Escape");
        await Expect(dialog).ToHaveCountAsync(0);

        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    // The first named M1 regression test, from a project's page: a
    // double click on Complete moves a repeating item on by exactly
    // one occurrence.
    [PlaywrightFact]
    public async Task CompletingARepeatingItem_AdvancesItExactlyOnce()
    {
        await using var host = await BrowserHost.StartAsync();
        var house = new Project("House");
        var ferns = new Item("Water the ferns")
        {
            State = ItemState.NextAction,
            Project = house,
        };
        // A Friday after the real today, so the next one is a week on.
        ferns.SetDue(new DateOnly(2099, 1, 2));
        ferns.Repeat(
            RecurrenceRule.Parse("FREQ=WEEKLY;BYDAY=FR"),
            RecurrenceMode.FixedSchedule,
            new DateOnly(2099, 1, 2));
        await SeedAsync(host, [house], ferns);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(
            browser,
            host,
            $"/projects/{house.Id}");
        await using var _ = context;
        var row = Row(page, "Water the ferns");
        var complete = Button(row, "Complete");
        await Expect(complete).ToBeEnabledAsync();

        await complete.DblClickAsync();

        await Expect(page.Locator(".notice")).ToContainTextAsync(
            "Completed 'Water the ferns'; next on Fri 9 Jan 2099");
        await Expect(row).ToContainTextAsync("Fri 9 Jan 2099");
        // Past the list's hold, so a second completion would show.
        await Expect(complete).ToBeEnabledAsync();
        var item = await ReadAsync(
            host,
            db => db.Items.AsNoTracking().SingleAsync(i => i.Id == ferns.Id));
        Assert.Equal(new DateOnly(2099, 1, 9), item.DueDate);
        Assert.NotNull(item.Recurrence);
        Assert.Null(item.CompletedAt);
        Assert.Equal(
            1,
            await ReadAsync(
                host,
                db => db.Completions.CountAsync(c => c.ItemId == ferns.Id)));
    }

    // From a project's page to a project in it, Blazor keeps the page
    // (enhanced navigation): the list must be the new project's.
    [PlaywrightFact]
    public async Task ToAProjectInIt_ShowsThatProjectsItems()
    {
        await using var host = await BrowserHost.StartAsync();
        var home = new Project("Home repairs");
        var shed = new Project("Fix the shed", home);
        var gutters = new Item("Clear the gutters")
        {
            State = ItemState.NextAction,
            Project = home,
        };
        var roof = new Item("Patch the shed roof")
        {
            State = ItemState.NextAction,
            Project = shed,
        };
        await SeedAsync(host, [home, shed], gutters, roof);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var (context, page) = await OpenAsync(
            browser,
            host,
            $"/projects/{home.Id}");
        await using var _ = context;
        await page.GetByLabel("New item").FillAsync("Typed for the parent");

        await page.Locator("main ul.projects")
            .GetByRole(AriaRole.Link, new() { Name = "Fix the shed" })
            .ClickAsync();

        await Expect(page.Locator("h1")).ToHaveTextAsync("Fix the shed");
        await Expect(page.Locator("main li.item > a"))
            .ToHaveTextAsync(["Patch the shed roof"]);
        await BrowserHost.WaitUntilLiveAsync(page);
        await Expect(page.GetByLabel("New item")).ToHaveValueAsync("");

        // A capture there files into the shed, not the parent.
        await page.GetByLabel("New item").FillAsync("Buy felt");
        await page.GetByLabel("New item").PressAsync("Enter");
        await Expect(Row(page, "Buy felt")).ToHaveCountAsync(1);
        var felt = await ReadAsync(
            host,
            db => db.Items.AsNoTracking()
                .Include(i => i.Project)
                .SingleAsync(i => i.Title == "Buy felt"));
        Assert.Equal(shed.Id, felt.Project!.Id);
    }
}
