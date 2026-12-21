using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Data;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// Todoist's quick-add words in the capture boxes: #project,
/// @context, p1 to p4 and {deadline} are highlighted as they are
/// typed, the names are offered after # and @, and the item is saved
/// with what they say. All on invented data.
/// </summary>
public sealed class QuickAddTokensTests
{
    private static async Task SeedAsync(BrowserHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Projects.Add(new Project("Home Repairs"));
        db.Projects.Add(new Project("Work"));
        db.Contexts.Add(new Context("errands"));
        db.Contexts.Add(new Context("phone"));
        await db.SaveChangesAsync();
    }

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

    private static async Task<Item> ItemAsync(
        BrowserHost host,
        string title)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        return await db.Items
            .Include(i => i.Project)
            .Include(i => i.Contexts)
            .SingleAsync(i => i.Title == title);
    }

    [PlaywrightFact]
    public async Task Inbox_HighlightsSuggestsAndSaves()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await InboxDisclosureTests.OpenInboxAsync(page);
        var field = page.GetByLabel("Capture");
        var suggestions = page.Locator(".capture-suggestions li");

        await field.PressSequentiallyAsync("Buy caulk #home");
        await Expect(suggestions).ToHaveTextAsync(["#Home Repairs"]);
        await field.PressAsync("Enter");
        await Expect(field).ToHaveValueAsync("Buy caulk #Home Repairs ");
        await Expect(suggestions).ToHaveCountAsync(0);
        await Expect(page.Locator(".capture-project"))
            .ToHaveTextAsync("#Home Repairs");

        await field.PressSequentiallyAsync("@");
        await Expect(suggestions).ToHaveTextAsync(["@errands", "@phone"]);
        await field.PressAsync("ArrowDown");
        await field.PressAsync("Tab");
        await Expect(field).ToHaveValueAsync(
            "Buy caulk #Home Repairs @phone ");
        await field.PressSequentiallyAsync("p2 tomorrow");
        await Expect(page.Locator(".capture-context"))
            .ToHaveTextAsync("@phone");
        await Expect(page.Locator(".capture-priority")).ToHaveTextAsync("p2");
        await Expect(page.Locator(".capture-date")).ToHaveTextAsync("tomorrow");

        await field.PressAsync("Enter");

        await Expect(field).ToHaveValueAsync("");
        var item = await ItemAsync(host, "Buy caulk");
        Assert.Equal("Home Repairs", item.Project?.Name);
        Assert.Equal(ItemState.NextAction, item.State);
        Assert.Equal(["phone"], item.Contexts.Select(c => c.Name));
        Assert.Equal(Priority.Medium, item.Priority);
        Assert.NotNull(item.DueDate);
    }

    // Escape closes the names without choosing one, and a name no
    // project has is not highlighted.
    [PlaywrightFact]
    public async Task QuickAdd_EscapeAndUnknownNames()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await page.GotoAsync("/next");
        var field = page.GetByLabel("Capture to inbox");
        var suggestions = page.Locator(".capture-suggestions li");

        await field.PressSequentiallyAsync("Call #w");
        await Expect(suggestions).ToContainTextAsync(["#Work"]);
        await field.PressAsync("Escape");
        await Expect(suggestions).ToHaveCountAsync(0);
        await field.PressSequentiallyAsync("ork {friday}");
        await Expect(page.Locator(".capture-project")).ToHaveTextAsync("#work");
        await Expect(page.Locator(".capture-deadline"))
            .ToHaveTextAsync("{friday}");

        await field.FillAsync("Call #Garden");
        await Expect(page.Locator(".capture-token")).ToHaveCountAsync(0);

        // A name chosen with the caret inside a word replaces all of it.
        await field.FillAsync("Call #Wrk now");
        await field.PressAsync("Home");
        for (var i = 0; i < "Call #W".Length; i++)
        {
            await field.PressAsync("ArrowRight");
        }

        await Expect(suggestions).ToContainTextAsync(["#Work"]);
        await field.PressAsync("Enter");
        await Expect(field).ToHaveValueAsync("Call #Work now");

        // So does one with a space in it, already typed out.
        await field.FillAsync("Call #Home Repairs now");
        await field.PressAsync("Home");
        for (var i = 0; i < "Call #H".Length; i++)
        {
            await field.PressAsync("ArrowRight");
        }

        await Expect(suggestions).ToContainTextAsync(["#Home Repairs", "#House"]);
        await field.PressAsync("Enter");
        await Expect(field).ToHaveValueAsync("Call #Home Repairs now");

        // And another name chosen there takes its place whole.
        await field.PressAsync("Home");
        for (var i = 0; i < "Call #H".Length; i++)
        {
            await field.PressAsync("ArrowRight");
        }

        await Expect(suggestions).ToContainTextAsync(["#House"]);
        await field.PressAsync("ArrowDown");
        await field.PressAsync("Enter");
        await Expect(field).ToHaveValueAsync("Call #House now");
    }
}
