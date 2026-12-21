using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Data;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// The date and time pickers on an item's page, on invented data:
/// a day picked in the calendar, by mouse or by keyboard, a time
/// picked from the list or typed, Escape leaving things as they were,
/// no browser date or time fields left, and the picker as a sheet
/// along the bottom on a phone, and under its button in the item
/// dialog over a scrolled list, in Chromium, Firefox and WebKit
/// (Safari's engine, where it once opened off the top of the screen),
/// the sheet on each of <see cref="Phones"/>. The
/// pickers' parts are tested on their own in Nudge.Web.Tests
/// (PickerTests, DateTextTests).
/// </summary>
public sealed class PickerTests
{
    private static async Task<(BrowserHost Host, Item Item)> StartAsync()
    {
        var host = await BrowserHost.StartAsync();
        var item = new Item("Invented errand");
        // A Monday.
        item.SetDue(new DateOnly(2099, 3, 2), new TimeOnly(9, 30));
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the picker test";
        db.Items.Add(item);
        await db.SaveChangesAsync();
        return (host, item);
    }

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
                ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/items/{item.Id}");
        await BrowserHost.WaitUntilLiveAsync(page);
        return page;
    }

    private static ILocator Picker(
        IPage page,
        string name)
    {
        return page.Locator($".picker:has([name='{name}'])");
    }

    private static async Task<Item> SavedAsync(
        BrowserHost host,
        Guid id,
        Func<Item, bool> saved)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            using var scope = host.Services.CreateScope();
            var db = scope.ServiceProvider
                .GetRequiredService<NudgeDbContext>();
            var item = await db.Items.AsNoTracking()
                .SingleAsync(i => i.Id == id);
            if (saved(item) || DateTime.UtcNow > deadline)
            {
                return item;
            }

            await Task.Delay(100);
        }
    }

    [PlaywrightFact]
    public async Task NoBrowserDateOrTimeFields_AreLeft()
    {
        var (host, item) = await StartAsync();
        await using var running = host;
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);

        await Expect(page.Locator("input[type=date], input[type=time]"))
            .ToHaveCountAsync(0);
        // Closed until opened.
        await Expect(page.Locator(".picker [popover]:visible"))
            .ToHaveCountAsync(0);
        foreach (var name in new[] { "date", "time", "deferUntil", "start" })
        {
            await Expect(Picker(page, name).Locator(".picker-button"))
                .ToBeEnabledAsync();
        }

        await page.GotoAsync("/inbox");
        await BrowserHost.WaitUntilLiveAsync(page);
        await Expect(page.Locator("input[type=date], input[type=time]"))
            .ToHaveCountAsync(0);
    }

    [PlaywrightFact]
    public async Task ADayClickedInTheCalendar_IsSaved_KeepingTheTime()
    {
        var (host, item) = await StartAsync();
        await using var running = host;
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var picker = Picker(page, "date");
        var button = picker.Locator(".picker-button");
        var popover = picker.Locator("[popover]");
        await Expect(button).ToHaveTextAsync("Mon 2 Mar 2099");

        await button.ClickAsync();
        await Expect(popover).ToBeVisibleAsync();
        await Expect(picker.Locator(".calendar-head .month"))
            .ToHaveTextAsync("March 2099");
        await Expect(picker.Locator(".picker-typed"))
            .ToHaveValueAsync("Mon 2 Mar 2099");
        await Expect(picker.Locator(".picker-typed")).ToBeFocusedAsync();
        await picker.GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions { Name = "Next month" })
            .ClickAsync();
        await Expect(picker.Locator(".calendar-head .month"))
            .ToHaveTextAsync("April 2099");
        await picker.Locator("[data-day='2099-04-15']").ClickAsync();

        await Expect(popover).ToBeHiddenAsync();
        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.DueDate == new DateOnly(2099, 4, 15));
        Assert.Equal(new DateOnly(2099, 4, 15), saved.DueDate);
        Assert.Equal(new TimeOnly(9, 30), saved.DueTime);
        await Expect(button).ToHaveTextAsync("Wed 15 Apr 2099");
        await Expect(page.Locator(".notice.in-place"))
            .ToContainTextAsync("Changed the due date of 'Invented errand'");
    }

    [PlaywrightFact]
    public async Task TheCalendar_WorksByKeyboard_AndEscapeChangesNothing()
    {
        var (host, item) = await StartAsync();
        await using var running = host;
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var picker = Picker(page, "date");
        var button = picker.Locator(".picker-button");
        var popover = picker.Locator("[popover]");

        // Escape closes it as it was.
        await button.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(picker.Locator(".picker-typed")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(popover).ToBeHiddenAsync();

        // The chosen day is the calendar's one Tab stop.
        await page.Keyboard.PressAsync("Enter");
        await Expect(popover).ToBeVisibleAsync();
        var chosen = picker.Locator("[data-day='2099-03-02']");
        await Expect(chosen).ToHaveAttributeAsync("tabindex", "0");
        await chosen.FocusAsync();

        await page.Keyboard.PressAsync("ArrowRight");
        await Expect(picker.Locator("[data-day='2099-03-03']"))
            .ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await Expect(picker.Locator("[data-day='2099-03-10']"))
            .ToBeFocusedAsync();
        // Weeks run Sunday to Saturday.
        await page.Keyboard.PressAsync("End");
        await Expect(picker.Locator("[data-day='2099-03-14']"))
            .ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await Expect(picker.Locator("[data-day='2099-03-21']"))
            .ToBeFocusedAsync();
        // Into the next month, turned over by its own button.
        await page.Keyboard.PressAsync("PageDown");
        await Expect(picker.Locator(".calendar-head .month"))
            .ToHaveTextAsync("April 2099");
        await Expect(picker.Locator("[data-day='2099-04-21']"))
            .ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowLeft");
        await page.Keyboard.PressAsync("Home");
        await Expect(picker.Locator("[data-day='2099-04-19']"))
            .ToBeFocusedAsync();
        Assert.Equal(
            new DateOnly(2099, 3, 2),
            (await SavedAsync(host, item.Id, _ => true)).DueDate);

        await page.Keyboard.PressAsync("Enter");

        await Expect(popover).ToBeHiddenAsync();
        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.DueDate == new DateOnly(2099, 4, 19));
        Assert.Equal(new DateOnly(2099, 4, 19), saved.DueDate);
    }

    [PlaywrightFact]
    public async Task ATime_IsPickedFromTheList_OrTyped()
    {
        var (host, item) = await StartAsync();
        await using var running = host;
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, item);
        var picker = Picker(page, "time");
        var button = picker.Locator(".picker-button");
        await Expect(button).ToHaveTextAsync("09:30");

        // The list opens at the time chosen.
        await button.ClickAsync();
        var chosen = picker.Locator(".time-list [data-time='09:30']");
        await Expect(chosen).ToHaveClassAsync("chosen");
        await Expect(chosen).ToBeInViewportAsync();
        await picker.Locator(".time-list [data-time='16:45']").ClickAsync();

        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.DueTime == new TimeOnly(16, 45));
        Assert.Equal(new TimeOnly(16, 45), saved.DueTime);
        await Expect(button).ToHaveTextAsync("16:45");

        await button.ClickAsync();
        var typed = picker.Locator(".picker-typed");
        await Expect(typed).ToHaveValueAsync("16:45");
        await typed.FillAsync("2:30pm");
        await typed.PressAsync("Enter");

        saved = await SavedAsync(
            host,
            item.Id,
            i => i.DueTime == new TimeOnly(14, 30));
        Assert.Equal(new TimeOnly(14, 30), saved.DueTime);
        Assert.Equal(new DateOnly(2099, 3, 2), saved.DueDate);

        await button.ClickAsync();
        await picker.GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions { Name = "No time" })
            .ClickAsync();
        saved = await SavedAsync(host, item.Id, i => i.DueTime is null);
        Assert.Null(saved.DueTime);
        await Expect(button).ToHaveTextAsync("Time");
    }

    [PlaywrightTheory]
    [InlineData("chromium")]
    [InlineData("webkit")]
    [InlineData("firefox")]
    public async Task InTheItemDialog_OverAScrolledList_ThePickerIsUnderItsButton(
        string engine)
    {
        await using var host = await BrowserHost.StartAsync();
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<NudgeDbContext>();
            db.Source = "seed";
            db.Description = "Invented data for the picker test";
            db.Items.AddRange(Enumerable.Range(1, 40)
                .Select(n => new Item($"Invented errand {n}")));
            await db.SaveChangesAsync();
        }

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright[engine].LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
            });
        await using var _ = context;
        var page = await context.NewPageAsync();
        await InboxDisclosureTests.OpenInboxAsync(page);
        var links = page.Locator("main li.item > a");
        await Expect(links).ToHaveCountAsync(40);

        // The list scrolled well down, then an item opened over it.
        await links.Last.ScrollIntoViewIfNeededAsync();
        var scrolled = await page.EvaluateAsync<double>("() => window.scrollY");
        Assert.True(scrolled > 300, $"scrolled only {scrolled}px");
        await links.Last.ClickAsync();
        var dialog = page.Locator("dialog.item-dialog[open]");
        await Expect(dialog.Locator("[data-live]")).ToHaveCountAsync(1);

        await ExpectUnderItsButtonAsync(
            engine, page, dialog, "date", scrolled);

        // Further down the dialog, the calendar drawn after the picker
        // opens makes it taller than it was when first placed.
        await dialog.Locator("summary:has(h2:text-is('Defer'))")
            .ClickAsync();
        await ExpectUnderItsButtonAsync(
            engine, page, dialog, "deferUntil", scrolled);
        await dialog.Locator("summary:has(h2:text-is('Repeat'))")
            .ClickAsync();
        await ExpectUnderItsButtonAsync(
            engine, page, dialog, "start", scrolled);
    }

    /// <summary>Opens the picker of the field of that name, and checks,
    /// once its calendar is drawn, that it is on the screen, and next
    /// to its button, under it or above it, where there is room for
    /// it; then closes it.</summary>
    private static async Task ExpectUnderItsButtonAsync(
        string engine,
        IPage page,
        ILocator dialog,
        string name,
        double scrolled)
    {
        var picker = dialog.Locator($".picker:has([name='{name}'])");
        var button = picker.Locator(".picker-button");
        var popover = picker.Locator("[popover]");
        await button.ScrollIntoViewIfNeededAsync();
        await button.ClickAsync();
        await Expect(popover.Locator(".calendar")).ToBeVisibleAsync();

        var where = "";
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (true)
        {
            var under = (await button.BoundingBoxAsync())!;
            var box = (await popover.BoundingBoxAsync())!;
            where = $"{engine} {name}:"
                + $" button {under.Y}..{under.Y + under.Height},"
                + $" picker {box.Y}..{box.Y + box.Height},"
                + $" {box.X}..{box.X + box.Width}, scrolled {scrolled}";
            // Next to its button where there is room for it, under
            // or above; on the screen in any case.
            var room = under.Y + under.Height + box.Height <= 900
                || under.Y - box.Height >= 0;
            var fits = box.Y >= 0
                && box.Y + box.Height <= 900
                && box.X >= 0
                && box.X + box.Width <= 1280
                && (!room
                    || Math.Abs(box.Y - (under.Y + under.Height)) <= 16
                    || Math.Abs(box.Y + box.Height - under.Y) <= 16);
            if (fits)
            {
                break;
            }

            Assert.True(DateTime.UtcNow < deadline, where);
            await Task.Delay(100);
        }

        // Escape closes the picker, not the dialog under it.
        await page.Keyboard.PressAsync("Escape");
        await Expect(popover).ToBeHiddenAsync();
        await Expect(dialog).ToHaveCountAsync(1);
    }

    [PlaywrightTheory]
    [MemberData(nameof(Phones.All), MemberType = typeof(Phones))]
    public async Task OnAPhone_ThePickerIsASheetAlongTheBottom(string phone)
    {
        var (host, item) = await StartAsync();
        await using var running = host;
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Phones.LaunchAsync(playwright, phone);
        var context = await Phones.NewContextAsync(
            playwright, browser, host, phone);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/items/{item.Id}");
        await BrowserHost.WaitUntilLiveAsync(page);
        var screen = page.ViewportSize!;

        foreach (var name in new[] { "date", "time" })
        {
            var picker = Picker(page, name);
            await picker.Locator(".picker-button").TapAsync();
            var popover = picker.Locator("[popover]");
            await Expect(popover).ToBeVisibleAsync();
            var box = (await popover.BoundingBoxAsync())!;
            Assert.True(
                box.X <= 1 && box.Width >= screen.Width - 2,
                $"{phone} {name}: at {box.X}, {box.Width}px wide");
            Assert.True(
                Math.Abs(box.Y + box.Height - screen.Height) <= 1,
                $"{phone} {name}: from {box.Y}, {box.Height}px high");
            var problems = await page.EvaluateAsync<string[]>(
                PhoneLayoutTests.Problems);
            Assert.True(
                problems.Length == 0,
                $"{phone} {name}: {string.Join("; ", problems)}");
            // No keyboard over the sheet until the box is tapped.
            await Expect(picker.Locator(".picker-typed"))
                .Not.ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Escape");
            await Expect(popover).ToBeHiddenAsync();
        }

        var date = Picker(page, "date");
        await date.Locator(".picker-button").TapAsync();
        await date.GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions { Name = "Tomorrow" })
            .TapAsync();
        var saved = await SavedAsync(
            host,
            item.Id,
            i => i.DueDate != new DateOnly(2099, 3, 2));
        Assert.NotEqual(new DateOnly(2099, 3, 2), saved.DueDate);
    }
}
