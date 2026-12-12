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
/// The Today view on invented data, at desktop (1280) and phone (375)
/// width, with the clock held still so that midnight cannot pass
/// during a test: rows are completed and rescheduled in place, move
/// between Overdue, Today and Next seven days, and come back with
/// Undo.
/// </summary>
public sealed class TodayTests
{
    private const string Books = "Renew the library books";
    private const string Ferns = "Water the ferns";
    private const string Plumber = "Hear back from the plumber";

    private static readonly TimeZoneInfo Zone =
        TimeZoneInfo.FindSystemTimeZoneById(NudgeWebFactory.TimeZone);

    private static ILocator Group(
        IPage page,
        string name)
    {
        return page.Locator(
            "section.group",
            new PageLocatorOptions
            {
                Has = page.Locator(
                    "h2",
                    new PageLocatorOptions
                    {
                        HasTextRegex = new Regex($"^{name}$"),
                    }),
            });
    }

    private static ILocator Row(
        ILocator scope,
        string title)
    {
        return scope.Locator(
            "li.item",
            new LocatorLocatorOptions { HasText = title });
    }

    private static ILocator Named(
        ILocator scope,
        string name)
    {
        return scope.GetByRole(
            AriaRole.Button,
            new LocatorGetByRoleOptions { Name = name, Exact = true });
    }

    private static Task PressAsync(
        ILocator target,
        bool phone)
    {
        return phone ? target.TapAsync() : target.ClickAsync();
    }

    /// <summary>An overdue next action, a repeating one due today
    /// that comes round again in three days, and a waiting-for item
    /// due in two days.</summary>
    private static async Task<(Guid Books, Guid Ferns)> SeedAsync(
        BrowserHost host,
        DateOnly today)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the Today test";

        var books = new Item(Books) { State = ItemState.NextAction };
        books.SetDue(today.AddDays(-2));
        db.Items.Add(books);

        var ferns = new Item(Ferns) { State = ItemState.NextAction };
        ferns.SetDue(today);
        ferns.Repeat(
            RecurrenceRule.Parse("FREQ=DAILY;INTERVAL=3"),
            RecurrenceMode.FixedSchedule,
            today);
        db.Items.Add(ferns);

        var plumber = new Item(Plumber) { State = ItemState.WaitingFor };
        plumber.SetDue(today.AddDays(2));
        db.Items.Add(plumber);
        await db.SaveChangesAsync();
        return (books.Id, ferns.Id);
    }

    private static async Task<Item> ItemAsync(
        BrowserHost host,
        Guid id)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        return await db.Items.AsNoTracking().SingleAsync(i => i.Id == id);
    }

    [PlaywrightTheory]
    [InlineData(1280)]
    [InlineData(375)]
    public async Task Rows_CompleteRescheduleAndUndo_InPlace(int width)
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var today = QuickDates.Today(clock.Now, Zone);
        await using var host = await BrowserHost.StartAsync(clock);
        var (books, ferns) = await SeedAsync(host, today);
        var phone = width < 600;
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = new ViewportSize
                {
                    Width = width,
                    Height = phone ? 812 : 900,
                },
                IsMobile = phone,
                HasTouch = phone,
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/today");
        await BrowserHost.WaitUntilLiveAsync(page);

        // Today is the first view after Search, and counts the late
        // and today's.
        var first = page.Locator("nav.views a[href='/today']");
        await Expect(first).ToHaveClassAsync(new Regex("active"));
        await Expect(first.Locator(".count")).ToHaveTextAsync("2");
        await Expect(page.Locator("section.group > h2")).ToHaveTextAsync(
            ["Overdue", "Today", "Next seven days"]);
        await Expect(Row(Group(page, "Next seven days"), Plumber)
                .Locator(".facts"))
            .ToContainTextAsync("Waiting for");
        await Expect(Row(Group(page, "Today"), Ferns).Locator(".facts"))
            .Not.ToContainTextAsync("Next action");
        if (phone)
        {
            var problems = await page.EvaluateAsync<string[]>(
                PhoneLayoutTests.Problems);
            Assert.True(problems.Length == 0, string.Join("; ", problems));
        }

        // Completing the repeating item moves it on three days, into
        // the next seven; Undo brings it back to today.
        await PressAsync(
            Named(Row(page.Locator("main"), Ferns), $"Complete '{Ferns}'"),
            phone);
        await Expect(Group(page, "Today")).ToHaveCountAsync(0);
        await Expect(Row(Group(page, "Next seven days"), Ferns))
            .ToHaveCountAsync(1);
        Assert.Equal(today.AddDays(3), (await ItemAsync(host, ferns)).DueDate);
        await PressAsync(Named(page.Locator(".notice"), "Undo"), phone);
        await Expect(Row(Group(page, "Today"), Ferns)).ToHaveCountAsync(1);
        Assert.Equal(today, (await ItemAsync(host, ferns)).DueDate);

        // Rescheduling the overdue item to tomorrow moves its row.
        var row = Row(page.Locator("main"), Books);
        await PressAsync(Named(row, $"Due date for '{Books}'"), phone);
        await PressAsync(
            row.Locator(".when-menu").GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions { Name = "Tomorrow" }),
            phone);
        await Expect(Group(page, "Overdue")).ToHaveCountAsync(0);
        await Expect(Row(Group(page, "Next seven days"), Books))
            .ToHaveCountAsync(1);
        Assert.Equal(today.AddDays(1), (await ItemAsync(host, books)).DueDate);
        await PressAsync(Named(page.Locator(".notice"), "Undo"), phone);
        await Expect(Row(Group(page, "Overdue"), Books)).ToHaveCountAsync(1);

        // Completing a plain item takes it off the page.
        await PressAsync(
            Named(Row(page.Locator("main"), Plumber), $"Complete '{Plumber}'"),
            phone);
        await Expect(Row(page.Locator("main"), Plumber)).ToHaveCountAsync(0);
        await PressAsync(Named(page.Locator(".notice"), "Undo"), phone);
        await Expect(Row(Group(page, "Next seven days"), Plumber))
            .ToHaveCountAsync(1);
    }

    // A choice by keyboard that moves a row to another group leaves the
    // focus on that row's date button, in its new group; one that
    // takes the row off the view gives it to the next row's.
    [PlaywrightFact]
    public async Task KeyboardChoice_FocusFollowsTheRow()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var today = QuickDates.Today(clock.Now, Zone);
        await using var host = await BrowserHost.StartAsync(clock);
        await SeedAsync(host, today);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/today");
        await BrowserHost.WaitUntilLiveAsync(page);
        var main = page.Locator("main");
        var books = Named(Row(main, Books), $"Due date for '{Books}'");
        var menu = Row(main, Books).Locator(".when-menu");

        // Opens the books' menu by keyboard and, once its buttons take
        // a choice again, Tabs to one and takes it.
        async Task ChooseAsync(
            string name,
            int tabs)
        {
            var choice = menu.GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions { Name = name });
            await books.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await Expect(menu).ToBeVisibleAsync();
            await Expect(choice).ToBeEnabledAsync();
            // The typed box takes the focus as the menu opens (see
            // pickers.js), on the toggle event that comes after; a Tab
            // pressed before it would start from the button instead.
            await Expect(menu.Locator(".picker-typed")).ToBeFocusedAsync();
            for (var i = 0; i < tabs; i++)
            {
                await page.Keyboard.PressAsync("Tab");
            }

            await Expect(choice).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Enter");
        }

        // Overdue to Today.
        await ChooseAsync("Today", 1);
        await Expect(Group(page, "Overdue")).ToHaveCountAsync(0);
        await Expect(Row(Group(page, "Today"), Books)).ToHaveCountAsync(1);
        await Expect(books).ToBeFocusedAsync();
        await page.WaitForTimeoutAsync(1200);
        await Expect(books).ToBeFocusedAsync();

        // Today to the next seven days.
        await ChooseAsync("Tomorrow", 2);
        await Expect(Row(Group(page, "Next seven days"), Books))
            .ToHaveCountAsync(1);
        await Expect(books).ToBeFocusedAsync();
        await page.WaitForTimeoutAsync(1200);
        await Expect(books).ToBeFocusedAsync();

        // Clearing the date takes the row off Today: the focus goes to
        // the next row's date button, the plumber's.
        var clear = Named(menu, "No date");
        await books.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(menu).ToBeVisibleAsync();
        await Expect(clear).ToBeEnabledAsync();
        await clear.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(Row(main, Books)).ToHaveCountAsync(0);
        var plumber = Named(Row(main, Plumber), $"Due date for '{Plumber}'");
        await Expect(plumber).ToBeFocusedAsync();
        await page.WaitForTimeoutAsync(1200);
        await Expect(plumber).ToBeFocusedAsync();
    }

    [PlaywrightFact]
    public async Task EmptyView_SaysSo_Once()
    {
        await using var host = await BrowserHost.StartAsync(
            new FixedClock(DateTimeOffset.UtcNow));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/today");
        await BrowserHost.WaitUntilLiveAsync(page);

        await Expect(page.Locator("p.empty")).ToHaveCountAsync(1);
        await Expect(page.Locator("section.group")).ToHaveCountAsync(0);
        await Expect(page.Locator("nav.views a .count")).ToHaveCountAsync(0);
    }
}
