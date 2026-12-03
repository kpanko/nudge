using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Data;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// An item's details are edited in place, on invented data: a field
/// saves when it loses the focus or is changed, with no page load and
/// with the Undo bar; a refusal is shown under its field, which keeps
/// what was typed; and edits made one straight after another are all
/// saved, in order.
/// </summary>
public sealed class ItemDetailsTests
{
    /// <summary>Set on the page's window; a page load would lose it.
    /// </summary>
    private const string Mark = "() => { window.nudgeNoLoad = true; }";

    private const string Marked = "() => window.nudgeNoLoad === true";

    private static async Task<IPage> OpenAsync(
        IBrowser browser,
        BrowserHost host,
        Item item)
    {
        var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/items/{item.Id}");
        await BrowserHost.WaitUntilLiveAsync(page);
        await page.EvaluateAsync(Mark);
        return page;
    }

    private static ILocator Field(
        IPage page,
        string section,
        string name)
    {
        return page.Locator(
            $"[data-section='{section}'] [name='{name}']");
    }

    private static async Task SeedAsync(
        BrowserHost host,
        Item item)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the item details test";
        db.Items.Add(item);
        await db.SaveChangesAsync();
    }

    private static async Task<Item> ItemAsync(
        BrowserHost host,
        Guid id)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        return await db.Items.AsNoTracking().SingleAsync(i => i.Id == id);
    }

    private static async Task<List<string>> WebChangesAsync(BrowserHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        return await db.Changes
            .Where(c => c.Source == "web")
            .OrderBy(c => c.Id)
            .Select(c => c.Description)
            .ToListAsync();
    }

    /// <summary>Waits, up to ten seconds, for the item to be saved
    /// as the test expects.</summary>
    private static async Task<Item> SavedAsync(
        BrowserHost host,
        Guid id,
        Func<Item, bool> saved)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var item = await ItemAsync(host, id);
            if (saved(item) || DateTime.UtcNow > deadline)
            {
                return item;
            }

            await Task.Delay(100);
        }
    }

    [PlaywrightFact]
    public async Task Fields_SaveOnBlurAndOnChange_WithNoPageLoad()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var notice = page.Locator(".notice.in-place");

        await Field(page, "title", "title").FillAsync("Invented errand, renamed");
        await Field(page, "title", "title").BlurAsync();

        await Expect(notice).ToContainTextAsync("Done: Edit item");
        await Expect(page.Locator("main h1"))
            .ToHaveTextAsync("Invented errand, renamed");
        Assert.Equal(
            "Invented errand, renamed",
            (await ItemAsync(host, item.Id)).Title);

        await Field(page, "priority", "priority").SelectOptionAsync("High");

        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.Priority == Priority.High);
        Assert.Equal(Priority.High, saved.Priority);

        await Field(page, "due", "date").FillAsync("2099-03-04");
        await Field(page, "due", "date").BlurAsync();

        saved = await SavedAsync(
            host,
            item.Id,
            i => i.DueDate == new DateOnly(2099, 3, 4));
        Assert.Equal(new DateOnly(2099, 3, 4), saved.DueDate);
        Assert.Equal(
            ["Edit item", "Edit item", "Reschedule item"],
            await WebChangesAsync(host));
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    [PlaywrightFact]
    public async Task Edit_IsTakenBack_ByTheUndoBar()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand") { Notes = "First note." };
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var notes = Field(page, "notes", "notes");
        var notice = page.Locator(".notice.in-place");

        await notes.FillAsync("Second note.");
        await notes.BlurAsync();
        await Expect(notice).ToContainTextAsync("Done: Edit item");
        Assert.Equal("Second note.", (await ItemAsync(host, item.Id)).Notes);

        await notice
            .GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Undo" })
            .ClickAsync();

        await Expect(notice).ToContainTextAsync("Undone: Undo change");
        await Expect(notes).ToHaveValueAsync("First note.");
        Assert.Equal("First note.", (await ItemAsync(host, item.Id)).Notes);
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    [PlaywrightFact]
    public async Task RefusedTitle_IsShownUnderItsField_AndKeepsTheText()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var title = Field(page, "title", "title");

        await title.FillAsync("   ");
        await title.BlurAsync();

        await Expect(page.Locator("[data-section='title'] [role=alert]"))
            .ToHaveTextAsync("Give the item a title.");
        await Expect(title).ToHaveValueAsync("   ");
        await Expect(page.Locator(".notice.in-place")).ToHaveCountAsync(0);
        Assert.Equal("Invented errand", (await ItemAsync(host, item.Id)).Title);
        Assert.Empty(await WebChangesAsync(host));

        await title.FillAsync("Invented errand, fixed");
        await title.PressAsync("Enter");

        await Expect(page.Locator("[data-section='title'] [role=alert]"))
            .ToHaveCountAsync(0);
        Assert.Equal(
            "Invented errand, fixed",
            (await SavedAsync(
                host,
                item.Id,
                i => i.Title == "Invented errand, fixed")).Title);
        Assert.Equal(["Edit item"], await WebChangesAsync(host));
    }

    // Edits made while the one before is still being saved wait their
    // turn: none is dropped, and they are saved in the order made.
    [PlaywrightFact]
    public async Task QuickEdits_AreAllSaved_InOrder()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);

        // Each fill moves the focus, which saves the field before. The
        // title is saved twice; the second must be the one kept.
        await Field(page, "title", "title").FillAsync("Invented errand, first");
        await Field(page, "notes", "notes").FillAsync("Quick note.");
        await Field(page, "title", "title").FillAsync("Invented errand, quick");
        await Field(page, "notes", "notes").FocusAsync();
        await Field(page, "priority", "priority").SelectOptionAsync("Low");
        await Field(page, "defer", "deferUntil").FillAsync("2099-05-06");
        await Field(page, "defer", "deferUntil").BlurAsync();

        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.DeferUntil is not null);
        Assert.Equal("Invented errand, quick", saved.Title);
        Assert.Equal("Quick note.", saved.Notes);
        Assert.Equal(Priority.Low, saved.Priority);
        Assert.Equal(new DateOnly(2099, 5, 6), saved.DeferUntil);
        Assert.Equal(
            Enumerable.Repeat("Edit item", 5),
            await WebChangesAsync(host));
        await Expect(page.Locator(".notice.in-place"))
            .ToContainTextAsync("Done: Edit item");
        await Expect(Field(page, "title", "title"))
            .ToHaveValueAsync("Invented errand, quick");
        await Expect(Field(page, "notes", "notes"))
            .ToHaveValueAsync("Quick note.");
    }

    // A preset saves at once; Custom waits for a rule to be typed.
    [PlaywrightFact]
    public async Task Repeat_PresetSavesAtOnce_CustomWaitsForItsRule()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented chore");
        item.SetDue(new DateOnly(2099, 3, 2));
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var preset = Field(page, "repeat", "preset");

        await preset.SelectOptionAsync("daily");

        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.Recurrence is not null);
        Assert.Equal("FREQ=DAILY", saved.Recurrence?.Rule.ToString());
        await Expect(page.Locator(".notice.in-place"))
            .ToContainTextAsync("Set repeat rule");

        await preset.SelectOptionAsync("custom");

        var rule = Field(page, "repeat", "rule");
        await Expect(rule).ToBeVisibleAsync();
        await Expect(preset).ToHaveValueAsync("custom");
        Assert.Equal(["Set repeat rule"], await WebChangesAsync(host));

        await rule.FillAsync("FREQ=WEEKLY;BYDAY=MO");
        await rule.PressAsync("Enter");

        saved = await SavedAsync(
            host,
            item.Id,
            i => i.Recurrence?.Rule.ToString() == "FREQ=WEEKLY;BYDAY=MO");
        Assert.Equal("FREQ=WEEKLY;BYDAY=MO", saved.Recurrence?.Rule.ToString());
        Assert.Equal(
            ["Set repeat rule", "Set repeat rule"],
            await WebChangesAsync(host));
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }
}
