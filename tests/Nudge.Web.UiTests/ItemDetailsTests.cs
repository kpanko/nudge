using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Components;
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

    /// <summary>A section's date or time picker, by its field's name.
    /// </summary>
    private static ILocator Picker(
        IPage page,
        string section,
        string name)
    {
        return page.Locator(
            $"[data-section='{section}'] .picker:has([name='{name}'])");
    }

    /// <summary>Opens a picker, types into its box and presses Enter,
    /// as the owner would.</summary>
    private static async Task TypeIntoPickerAsync(
        IPage page,
        string section,
        string name,
        string words)
    {
        var picker = Picker(page, section, name);
        await picker.Locator(".picker-button").ClickAsync();
        var typed = picker.Locator(".picker-typed");
        await Expect(typed).ToBeVisibleAsync();
        await typed.FillAsync(words);
        await typed.PressAsync("Enter");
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

        await Expect(notice).ToContainTextAsync(
            "Renamed 'Invented errand' to 'Invented errand, renamed'.");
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

        await TypeIntoPickerAsync(page, "due", "date", "2099-03-04");

        saved = await SavedAsync(
            host,
            item.Id,
            i => i.DueDate == new DateOnly(2099, 3, 4));
        Assert.Equal(new DateOnly(2099, 3, 4), saved.DueDate);
        Assert.Equal(
            [
                "Renamed 'Invented errand' to 'Invented errand, renamed'",
                "Set 'Invented errand, renamed' to high priority",
                "Changed the due date of 'Invented errand, renamed'"
                    + " to Wed 4 Mar 2099",
            ],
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
        await Expect(notice)
            .ToContainTextAsync("Changed the notes of 'Invented errand'.");
        Assert.Equal("Second note.", (await ItemAsync(host, item.Id)).Notes);

        await notice
            .GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Undo" })
            .ClickAsync();

        await Expect(notice).ToContainTextAsync(
            "Undid: Changed the notes of 'Invented errand'.");
        await Expect(notes).ToHaveValueAsync("First note.");
        Assert.Equal("First note.", (await ItemAsync(host, item.Id)).Notes);
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    [PlaywrightFact]
    public async Task Rename_AndUndo_UpdateTheDocumentTitle()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        await Expect(page).ToHaveTitleAsync("Invented errand - Nudge");
        var initial = await page.APIRequest.GetAsync($"/items/{item.Id}");
        Assert.Contains("<title>Invented errand - Nudge</title>", await initial.TextAsync());

        var title = Field(page, "title", "title");
        await title.FillAsync("Errand & supplies");
        await title.BlurAsync();
        await Expect(page).ToHaveTitleAsync("Errand & supplies - Nudge");

        await Button(page.Locator(".notice.in-place"), "Undo").ClickAsync();
        await Expect(page).ToHaveTitleAsync("Invented errand - Nudge");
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
        Assert.Equal(
            ["Renamed 'Invented errand' to 'Invented errand, fixed'"],
            await WebChangesAsync(host));
    }

    // The duration is typed in words and shown back the same way;
    // the deadline has the date picker; both are cleared by emptying.
    [PlaywrightFact]
    public async Task DurationAndDeadline_SaveInPlace_AndClear()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var duration = Field(page, "duration", "duration");

        await duration.FillAsync("90 min");
        await duration.BlurAsync();
        var saved = await SavedAsync(host, item.Id, i => i.Duration == 90);
        Assert.Equal(90, saved.Duration);
        await Expect(duration).ToHaveValueAsync("1h 30m");
        await Expect(page.Locator(".fact.duration")).ToHaveTextAsync("1h 30m");

        await TypeIntoPickerAsync(page, "deadline", "deadline", "2099-03-04");
        saved = await SavedAsync(
            host,
            item.Id,
            i => i.Deadline is not null);
        Assert.Equal(new DateOnly(2099, 3, 4), saved.Deadline);
        Assert.Null(saved.DueDate);

        await duration.FillAsync("");
        await duration.BlurAsync();
        saved = await SavedAsync(host, item.Id, i => i.Duration is null);
        Assert.Null(saved.Duration);
        Assert.Equal(
            [
                "Set the duration of 'Invented errand' to 1h 30m",
                "Set the deadline of 'Invented errand' to Wed 4 Mar 2099",
                "Cleared the duration of 'Invented errand'",
            ],
            await WebChangesAsync(host));
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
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
        // title is saved twice; the second must be the one kept. The
        // first save is held until all the edits are made.
        host.Saves.Hold();
        await Field(page, "title", "title").FillAsync("Invented errand, first");
        await Field(page, "notes", "notes").FillAsync("Quick note.");
        await host.Saves.ReachedAsync();
        await Field(page, "title", "title").FillAsync("Invented errand, quick");
        await Field(page, "notes", "notes").FocusAsync();
        await Field(page, "priority", "priority").SelectOptionAsync("Low");
        await TypeIntoPickerAsync(page, "defer", "deferUntil", "6 May 2099");
        Assert.Empty(await WebChangesAsync(host));
        host.Saves.Release();

        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.DeferUntil is not null);
        Assert.Equal("Invented errand, quick", saved.Title);
        Assert.Equal("Quick note.", saved.Notes);
        Assert.Equal(Priority.Low, saved.Priority);
        Assert.Equal(new DateOnly(2099, 5, 6), saved.DeferUntil);
        Assert.Equal(
            [
                "Renamed 'Invented errand' to 'Invented errand, first'",
                "Changed the notes of 'Invented errand, first'",
                "Renamed 'Invented errand, first'"
                    + " to 'Invented errand, quick'",
                "Set 'Invented errand, quick' to low priority",
                "Deferred 'Invented errand, quick' until Wed 6 May 2099",
            ],
            await WebChangesAsync(host));
        await Expect(page.Locator(".notice.in-place"))
            .ToContainTextAsync(
                "Deferred 'Invented errand, quick' until Wed 6 May 2099.");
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
        const string DailyFromMonday = "Set 'Invented chore' to repeat every"
            + " day, on a fixed schedule; next on Mon 2 Mar 2099";

        await preset.SelectOptionAsync("daily");

        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.Recurrence is not null);
        Assert.Equal("FREQ=DAILY", saved.Recurrence?.Rule.ToString());
        await Expect(page.Locator(".notice.in-place"))
            .ToContainTextAsync(DailyFromMonday);

        await preset.SelectOptionAsync("custom");

        var rule = Field(page, "repeat", "rule");
        await Expect(rule).ToBeVisibleAsync();
        await Expect(preset).ToHaveValueAsync("custom");
        Assert.Equal([DailyFromMonday], await WebChangesAsync(host));

        await rule.FillAsync("FREQ=WEEKLY;BYDAY=MO");
        await rule.PressAsync("Enter");

        saved = await SavedAsync(
            host,
            item.Id,
            i => i.Recurrence?.Rule.ToString() == "FREQ=WEEKLY;BYDAY=MO");
        Assert.Equal("FREQ=WEEKLY;BYDAY=MO", saved.Recurrence?.Rule.ToString());
        Assert.Equal(
            [
                DailyFromMonday,
                "Set 'Invented chore' to repeat every week on Monday,"
                    + " on a fixed schedule; next on Mon 2 Mar 2099",
            ],
            await WebChangesAsync(host));
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    private static ILocator Button(
        ILocator scope,
        string name)
    {
        return scope.GetByRole(
            AriaRole.Button,
            new LocatorGetByRoleOptions { Name = name, Exact = true });
    }

    private static ILocator Alert(
        IPage page,
        string section)
    {
        return page.Locator($"[data-section='{section}'] [role=alert]");
    }

    /// <summary>A weekly item on Fridays, due on Friday 2 January
    /// 2099, after the real today.</summary>
    private static Item Weekly(string title)
    {
        var item = new Item(title) { State = ItemState.NextAction };
        item.SetDue(new DateOnly(2099, 1, 2));
        item.Repeat(
            RecurrenceRule.Parse("FREQ=WEEKLY;BYDAY=FR"),
            RecurrenceMode.FixedSchedule,
            new DateOnly(2099, 1, 2));
        return item;
    }

    // A button clicked while a field is being saved waits its turn:
    // leaving the title for Complete saves the title, then completes.
    [PlaywrightFact]
    public async Task TitleEdited_ThenCompleteAtOnce_BothHappen()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);

        host.Saves.Hold();
        await Field(page, "title", "title").FillAsync("Invented errand, done");
        await Button(page.Locator("main"), "Complete").ClickAsync();
        await host.Saves.ReachedAsync();
        // Time for the click to reach the circuit while the title is
        // held unsaved.
        await Task.Delay(500);
        Assert.Empty(await WebChangesAsync(host));
        host.Saves.Release();

        await Expect(page.Locator("p.done")).ToContainTextAsync("Completed");
        await Expect(page.Locator(".notice.in-place"))
            .ToContainTextAsync("Completed 'Invented errand, done'.");
        var saved = await ItemAsync(host, item.Id);
        Assert.Equal("Invented errand, done", saved.Title);
        Assert.NotNull(saved.CompletedAt);
        Assert.Equal(
            [
                "Renamed 'Invented errand' to 'Invented errand, done'",
                "Completed 'Invented errand, done'",
            ],
            await WebChangesAsync(host));
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    // Undo clicked while a field is being saved waits its turn too,
    // and takes back the change the bar showed when it was clicked.
    [PlaywrightFact]
    public async Task TitleEdited_ThenUndoAtOnce_BothHappen()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand") { Notes = "First note." };
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var notice = page.Locator(".notice.in-place");
        const string Noted = "Changed the notes of 'Invented errand'";
        await Field(page, "notes", "notes").FillAsync("Second note.");
        await Field(page, "notes", "notes").BlurAsync();
        await Expect(notice)
            .ToContainTextAsync("Changed the notes of 'Invented errand'.");

        host.Saves.Hold();
        await Field(page, "title", "title").FillAsync("Invented errand, renamed");
        await Button(notice, "Undo").ClickAsync();
        await host.Saves.ReachedAsync();
        await Task.Delay(500);
        Assert.Equal([Noted], await WebChangesAsync(host));
        host.Saves.Release();

        await Expect(notice).ToContainTextAsync("Undid: " + Noted + ".");
        var saved = await ItemAsync(host, item.Id);
        Assert.Equal("Invented errand, renamed", saved.Title);
        Assert.Equal("First note.", saved.Notes);
        Assert.Equal(
            [
                Noted,
                "Renamed 'Invented errand' to 'Invented errand, renamed'",
                "Undid: " + Noted,
            ],
            await WebChangesAsync(host));
        await Expect(Field(page, "notes", "notes")).ToHaveValueAsync("First note.");
        await Expect(Field(page, "title", "title"))
            .ToHaveValueAsync("Invented errand, renamed");
    }

    // Complete on the item's page works in place, with the Undo bar.
    // The first named M1 regression test from this page: a double
    // click moves a repeating item on by exactly one occurrence.
    [PlaywrightFact]
    public async Task Complete_InPlace_DoubleClickAdvancesOnce_AndUndoTakesItBack()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = Weekly("Invented watering");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var notice = page.Locator(".notice.in-place");
        var complete = page.Locator("[data-section='complete'] button");
        await Expect(complete).ToContainTextAsync("Fri 2 Jan 2099");
        const string Completed =
            "Completed 'Invented watering'; next on Fri 9 Jan 2099";

        await complete.DblClickAsync();

        await Expect(notice).ToContainTextAsync(Completed + ".");
        await Expect(complete).ToContainTextAsync("Fri 9 Jan 2099");
        // Past the double click guard, so a second completion would
        // have been made by now.
        await Task.Delay(1500);
        var saved = await ItemAsync(host, item.Id);
        Assert.Equal(new DateOnly(2099, 1, 9), saved.DueDate);
        Assert.NotNull(saved.Recurrence);
        Assert.Null(saved.CompletedAt);
        Assert.Equal([Completed], await WebChangesAsync(host));

        await Button(notice, "Undo").ClickAsync();

        await Expect(notice).ToContainTextAsync("Undid: " + Completed + ".");
        await Expect(complete).ToContainTextAsync("Fri 2 Jan 2099");
        Assert.Equal(
            new DateOnly(2099, 1, 2),
            (await ItemAsync(host, item.Id)).DueDate);
        Assert.True(await page.EvaluateAsync<bool>(Marked), "a page loaded");
    }

    // Custom chosen with the rule as shown sends nothing; a change of
    // mode then saves the rule as shown with it; and stopping the
    // repeat draws the section again from the item.
    [PlaywrightFact]
    public async Task Repeat_ModeAfterCustom_Saves_AndStopRedrawsTheSection()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = Weekly("Invented watering");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var preset = Field(page, "repeat", "preset");
        var rule = Field(page, "repeat", "rule");
        const string AfterCompletion = "Set 'Invented watering' to repeat"
            + " every week on Friday, at least a week after completion;"
            + " next on Fri 2 Jan 2099";

        await preset.SelectOptionAsync("custom");
        await Expect(rule).ToBeVisibleAsync();
        await Field(page, "repeat", "mode").SelectOptionAsync("AfterCompletion");

        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.Recurrence?.Mode == RecurrenceMode.AfterCompletion);
        Assert.Equal(RecurrenceMode.AfterCompletion, saved.Recurrence?.Mode);
        Assert.Equal("FREQ=WEEKLY;BYDAY=FR", saved.Recurrence?.Rule.ToString());
        Assert.Equal([AfterCompletion], await WebChangesAsync(host));

        await preset.SelectOptionAsync("custom");
        await Expect(rule).ToBeVisibleAsync();
        await Button(page.Locator("main"), "Stop repeating").ClickAsync();

        await Expect(preset).ToHaveValueAsync("");
        await Expect(rule).ToHaveValueAsync("");
        await Expect(rule).ToBeHiddenAsync();
        Assert.Null((await ItemAsync(host, item.Id)).Recurrence);
        Assert.Equal(
            [
                AfterCompletion,
                "Stopped repeating 'Invented watering'",
            ],
            await WebChangesAsync(host));
    }

    // A date field that reads as text (a browser without a date
    // picker) can send a date that is not one: it is refused under
    // its field. The browser side of Refusal_ForABadDate_IsShownOnThePage.
    [PlaywrightFact]
    public async Task BadDate_IsRefusedUnderItsField()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);

        await TypeIntoPickerAsync(page, "defer", "deferUntil", "soon");

        var picker = Picker(page, "defer", "deferUntil");
        await Expect(picker.Locator(".date-panel .error"))
            .ToHaveTextAsync(DateText.Refusal);
        await Expect(picker.Locator(".picker-typed")).ToHaveValueAsync("soon");
        await Expect(picker.Locator("[popover]")).ToBeVisibleAsync();
        await Expect(Field(page, "defer", "deferUntil")).ToHaveValueAsync("");
        Assert.Null((await ItemAsync(host, item.Id)).DeferUntil);
        Assert.Empty(await WebChangesAsync(host));
    }

    // The browser side of RuleTypedUnderAPreset_IsRefused_AndNothingChanges.
    [PlaywrightFact]
    public async Task RuleTypedUnderAPreset_IsRefusedUnderItsField()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = Weekly("Invented watering");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var rule = Field(page, "repeat", "rule");
        await page.Locator("[data-section='repeat'] summary").ClickAsync();

        await rule.FillAsync("FREQ=DAILY");
        await rule.PressAsync("Enter");

        await Expect(Alert(page, "repeat")).ToContainTextAsync("Choose Custom");
        await Expect(rule).ToHaveValueAsync("FREQ=DAILY");
        Assert.Equal(
            "FREQ=WEEKLY;BYDAY=FR",
            (await ItemAsync(host, item.Id)).Recurrence?.Rule.ToString());
        Assert.Empty(await WebChangesAsync(host));
    }

    // Minutes count only under Custom, so typing them chooses Custom
    // and they are saved. MinutesTypedUnderAPreset_AreRefused checks
    // that a write naming a preset with minutes is still refused.
    [PlaywrightFact]
    public async Task MinutesTyped_ChooseCustom_AndAreSaved()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        item.SetDue(new DateOnly(2099, 3, 2));
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        await page.Locator("[data-section='add-reminder'] summary").ClickAsync();

        await Field(page, "add-reminder", "offsetMinutes").FillAsync("120");
        await Expect(Field(page, "add-reminder", "reminder"))
            .ToHaveValueAsync("custom");
        await Button(page.Locator("main"), "Add reminder").ClickAsync();

        await Expect(page.Locator(".notice.in-place"))
            .ToContainTextAsync(
                "Added a reminder to 'Invented errand', 02:00 on the"
                + " due day.");
        Assert.Equal(
            [TimeSpan.FromMinutes(120)],
            (await ItemAsync(host, item.Id))
                .Reminders.Select(r => r.Offset!.Value));
        await Expect(Alert(page, "add-reminder")).ToHaveCountAsync(0);
    }

    // Minutes typed, then a preset chosen again: the minutes are not
    // dropped silently but refused under their field.
    [PlaywrightFact]
    public async Task MinutesTypedUnderAPreset_AreRefusedUnderTheirField()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        item.SetDue(new DateOnly(2099, 3, 2));
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        await page.Locator("[data-section='add-reminder'] summary").ClickAsync();

        await Field(page, "add-reminder", "offsetMinutes").FillAsync("120");
        await Field(page, "add-reminder", "reminder")
            .SelectOptionAsync("day-0900");
        await Button(page.Locator("main"), "Add reminder").ClickAsync();

        await Expect(Alert(page, "add-reminder"))
            .ToContainTextAsync("Choose Custom");
        Assert.Empty((await ItemAsync(host, item.Id)).Reminders);
        Assert.Empty(await WebChangesAsync(host));
    }

    // What the page does with no choice of how often: a change of mode
    // has no rule to send, so nothing is sent and nothing is refused.
    // NoChoice_IsRefused checks ItemEdits refuses such a write.
    [PlaywrightFact]
    public async Task NoChoice_SendsNothing_AndShowsNoRefusal()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        item.SetDue(new DateOnly(2099, 3, 2));
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var mode = Field(page, "repeat", "mode");

        await mode.SelectOptionAsync("AfterCompletion");
        await Field(page, "title", "title").FocusAsync();
        await Task.Delay(500);

        await Expect(mode).ToHaveValueAsync("AfterCompletion");
        await Expect(Alert(page, "repeat")).ToHaveCountAsync(0);
        Assert.Null((await ItemAsync(host, item.Id)).Recurrence);
        Assert.Empty(await WebChangesAsync(host));
    }

    // A due time the owner does not touch is kept exactly, fractions
    // of a second the field cannot show included.
    [PlaywrightFact]
    public async Task DateChanged_KeepsTheExactDueTime()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented call");
        var time = new TimeOnly(9, 30, 45, 123);
        item.SetDue(new DateOnly(2099, 3, 2), time);
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        await Expect(Field(page, "due", "time")).ToHaveValueAsync("09:30:45");

        await Expect(Picker(page, "due", "time").Locator(".picker-button"))
            .ToHaveTextAsync("09:30:45");
        await TypeIntoPickerAsync(page, "due", "date", "2099-03-03");

        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.DueDate == new DateOnly(2099, 3, 3));
        Assert.Equal(new DateOnly(2099, 3, 3), saved.DueDate);
        Assert.Equal(time, saved.DueTime);
        Assert.Equal(
            ["Changed the due date of 'Invented call' to Tue 3 Mar 2099 09:30"],
            await WebChangesAsync(host));
    }

    // Starting is sent only with a change of the rule, and cleared
    // once it is saved.
    [PlaywrightFact]
    public async Task Starting_IsSentOnlyWithARuleChange()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented chore");
        item.SetDue(new DateOnly(2099, 3, 2));
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var start = Field(page, "repeat", "start");

        await TypeIntoPickerAsync(page, "repeat", "start", "10 mar 2099");
        await Expect(start).ToHaveValueAsync("2099-03-10");
        await Task.Delay(500);
        Assert.Empty(await WebChangesAsync(host));

        await Field(page, "repeat", "preset").SelectOptionAsync("daily");

        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.Recurrence is not null);
        Assert.Equal("FREQ=DAILY", saved.Recurrence?.Rule.ToString());
        Assert.Equal(new DateOnly(2099, 3, 10), saved.DueDate);
        await Expect(start).ToHaveValueAsync("");
        Assert.Equal(
            [
                "Set 'Invented chore' to repeat every day, on a fixed"
                    + " schedule; next on Tue 10 Mar 2099",
            ],
            await WebChangesAsync(host));
    }

    // A time changed and changed back before the first save is done
    // is saved as typed: the last one made is the one kept.
    [PlaywrightFact]
    public async Task TimeChangedAndBack_KeepsTheLastTime()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented call");
        var nine = new TimeOnly(9, 0);
        item.SetDue(new DateOnly(2099, 3, 2), nine);
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var time = Field(page, "due", "time");
        var picker = Picker(page, "due", "time");

        await picker.Locator(".picker-button").ClickAsync();
        await picker.Locator("[data-time='10:00']").ClickAsync();
        await picker.Locator(".picker-button").ClickAsync();
        await picker.Locator("[data-time='09:00']").ClickAsync();

        await Expect(page.Locator(".notice.in-place"))
            .ToContainTextAsync(
                "Changed the due time of 'Invented call' to 09:00.");
        await Task.Delay(1000);
        Assert.Equal(nine, (await ItemAsync(host, item.Id)).DueTime);
        Assert.Equal(
            [
                "Changed the due time of 'Invented call' to 10:00",
                "Changed the due time of 'Invented call' to 09:00",
            ],
            await WebChangesAsync(host));
        await Expect(time).ToHaveValueAsync("09:00");
    }

    // A rule refused under a preset is not dropped; emptying it, as
    // the refusal says, saves the preset.
    [PlaywrightFact]
    public async Task RefusedRule_EmptiedAsTold_SavesThePreset()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = Weekly("Invented watering");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var rule = Field(page, "repeat", "rule");
        await page.Locator("[data-section='repeat'] summary").ClickAsync();
        await rule.FillAsync("FREQ=DAILY");
        await rule.PressAsync("Enter");
        await Expect(Alert(page, "repeat")).ToContainTextAsync("empty the rule");

        await Field(page, "repeat", "preset").SelectOptionAsync("monthly");
        await Expect(Alert(page, "repeat")).ToContainTextAsync("Choose Custom");
        await rule.FillAsync("");
        await rule.PressAsync("Enter");

        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.Recurrence?.Rule.ToString() == "FREQ=MONTHLY");
        Assert.Equal("FREQ=MONTHLY", saved.Recurrence?.Rule.ToString());
        await Expect(Alert(page, "repeat")).ToHaveCountAsync(0);
        await Expect(rule).ToHaveValueAsync("FREQ=MONTHLY");
        Assert.Equal(
            [
                "Set 'Invented watering' to repeat every month, on a"
                    + " fixed schedule; next on Fri 2 Jan 2099",
            ],
            await WebChangesAsync(host));
    }

    // The browser tab's title follows the item, after a rename and
    // after its undo.
    [PlaywrightFact]
    public async Task TabTitle_FollowsARename_AndItsUndo()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        await Expect(page).ToHaveTitleAsync("Invented errand - Nudge");
        var notice = page.Locator(".notice.in-place");

        await Field(page, "title", "title").FillAsync("Invented errand, renamed");
        await Field(page, "title", "title").PressAsync("Enter");

        await Expect(page).ToHaveTitleAsync("Invented errand, renamed - Nudge");
        await Button(notice, "Undo").ClickAsync();
        await Expect(notice).ToContainTextAsync(
            "Undid: Renamed 'Invented errand' to 'Invented errand, renamed'.");
        await Expect(page).ToHaveTitleAsync("Invented errand - Nudge");
    }

    // Minutes typed for the next reminder while one is being added,
    // without leaving the field, are kept when the first is saved.
    [PlaywrightFact]
    public async Task MinutesTypedWhileAReminderIsSaved_AreKept()
    {
        await using var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        item.SetDue(new DateOnly(2099, 3, 2), new TimeOnly(14, 0));
        await SeedAsync(host, item);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var minutes = Field(page, "add-reminder", "offsetMinutes");
        await Field(page, "add-reminder", "reminder").SelectOptionAsync("custom");
        await page.Locator("[data-section='add-reminder'] summary").ClickAsync();
        await minutes.FillAsync("-30");
        host.Saves.Hold();

        await Button(page.Locator("main"), "Add reminder").ClickAsync();
        await host.Saves.ReachedAsync();
        // Filled in place, with no change event, as typing does,
        // while the reminder is held unsaved.
        await minutes.FillAsync("-60");
        // Time for the input to reach the circuit before the save
        // goes on; nothing on the page shows that it has.
        await Task.Delay(500);
        Assert.Empty((await ItemAsync(host, item.Id)).Reminders);
        host.Saves.Release();

        await Expect(page.Locator(".notice.in-place"))
            .ToContainTextAsync(
                "Added a reminder to 'Invented errand', 30 minutes"
                + " before the due time.");
        await Task.Delay(500);
        await Expect(minutes).ToHaveValueAsync("-60");
        await Expect(minutes).ToBeFocusedAsync();
        var saved = await ItemAsync(host, item.Id);
        Assert.Equal(
            [TimeSpan.FromMinutes(-30)],
            saved.Reminders.Select(r => r.Offset!.Value));
    }
}
