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
/// The rows of the inbox and the next actions, on invented data, at
/// desktop (1280) and phone (375) width: a round complete button
/// named for its item, the facts on one line, and a quick date menu
/// that works by mouse, keyboard and touch and closes on Escape or a
/// click outside.
/// </summary>
public sealed class LightRowTests
{
    private const string Ferns = "Water the ferns";
    private const string Parcel = "Post the parcel to the cousins";

    private static DateOnly Today()
    {
        return QuickDates.Today(
            DateTimeOffset.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById(NudgeWebFactory.TimeZone));
    }

    private static ILocator Row(
        IPage page,
        string title)
    {
        return page.Locator(
            "li.item",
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

    private static ILocator DateButton(
        ILocator row,
        string title)
    {
        return Named(row, $"Due date for '{title}'");
    }

    private static ILocator Menu(ILocator row)
    {
        return row.Locator(".when-menu");
    }

    private static ILocator Choice(
        ILocator row,
        string name)
    {
        return Menu(row).GetByRole(
            AriaRole.Button,
            new LocatorGetByRoleOptions { Name = name });
    }

    private static async Task<IPage> OpenAsync(
        IBrowser browser,
        BrowserHost host,
        int width)
    {
        var phone = width < 600;
        var context = await browser.NewContextAsync(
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
        await page.GotoAsync("/next");
        await BrowserHost.WaitUntilLiveAsync(page);
        return page;
    }

    /// <summary>A repeating item due today, with a reminder, and a
    /// plain one due later, with a project, a context and a priority,
    /// so that its facts are longer than a phone's line. One context
    /// each, so each is listed once.</summary>
    private static async Task<(Guid Ferns, Guid Parcel)> SeedAsync(
        BrowserHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the row test";
        var today = Today();

        var ferns = new Item(Ferns) { State = ItemState.NextAction };
        ferns.SetDue(today, new TimeOnly(8, 0));
        ferns.Repeat(
            RecurrenceRule.Parse("FREQ=DAILY;INTERVAL=3"),
            RecurrenceMode.FixedSchedule,
            today);
        ferns.AddReminder(Reminder.FromDue(TimeSpan.FromMinutes(-30)));
        db.Items.Add(ferns);

        var project = new Project("Family birthdays and other occasions");
        var town = new Context("errands in town on a weekday");
        db.Projects.Add(project);
        db.Contexts.Add(town);
        var parcel = new Item(Parcel)
        {
            State = ItemState.NextAction,
            Project = project,
            Priority = Priority.High,
        };
        parcel.AddContext(town);
        parcel.SetDue(today.AddDays(9));
        db.Items.Add(parcel);
        await db.SaveChangesAsync();
        return (ferns.Id, parcel.Id);
    }

    private static async Task<Item> ItemAsync(
        BrowserHost host,
        Guid id)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        return await db.Items
            .AsNoTracking()
            .SingleAsync(i => i.Id == id);
    }

    private static Task<bool> IsOpenAsync(ILocator menu)
    {
        return menu.EvaluateAsync<bool>("e => e.matches(':popover-open')");
    }

    [PlaywrightTheory]
    [InlineData(1280)]
    [InlineData(375)]
    public async Task Rows_HaveARoundCheck_AndOneLineOfFacts(int width)
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, width);

        var row = Row(page, Parcel);
        var check = Named(row, $"Complete '{Parcel}'");
        await Expect(check).ToBeVisibleAsync();
        var shape = await check.EvaluateAsync<double[]>(
            """
            e => {
              const box = getComputedStyle(e, '::before');
              const own = e.getBoundingClientRect();
              return [
                parseFloat(box.width),
                parseFloat(box.height),
                parseFloat(box.borderTopLeftRadius),
                own.width,
                own.height,
              ];
            }
            """);
        Assert.Equal(shape[0], shape[1]);
        Assert.True(shape[2] >= shape[0] / 2, "the box is not round");
        Assert.True(
            shape[3] <= 48 && shape[4] <= 48,
            $"the button is {shape[3]}x{shape[4]}px");
        if (width < 600)
        {
            Assert.True(shape[4] >= 44, $"the button is {shape[4]}px high");
        }

        // One line, cut short with an ellipsis rather than wrapped.
        var facts = row.Locator(".facts");
        var line = await facts.EvaluateAsync<double[]>(
            """
            e => [
              e.getBoundingClientRect().height,
              parseFloat(getComputedStyle(e).lineHeight)
                || parseFloat(getComputedStyle(e).fontSize) * 1.6,
            ]
            """);
        Assert.True(
            line[0] < line[1] * 1.5,
            $"the facts are {line[0]}px high, a line is {line[1]}px");
        Assert.Equal(
            "ellipsis",
            await facts.EvaluateAsync<string>(
                "e => getComputedStyle(e).textOverflow"));
        await Expect(facts).ToContainTextAsync("errands");
        await Expect(facts).ToContainTextAsync("Family birthdays");

        // Only a date due today or late has a colour.
        var colours = await page.EvaluateAsync<string[]>(
            """
            () => [
              getComputedStyle(document.querySelector('.when-button')).color,
              ...[...document.querySelectorAll('li.item .facts > .fact')]
                .filter(f => f.textContent.trim().startsWith('due'))
                .map(f => getComputedStyle(f).color),
            ]
            """);
        var muted = colours[0];
        Assert.Equal(3, colours.Length);
        Assert.Contains(colours.Skip(1), c => c != muted);
        Assert.Contains(colours.Skip(1), c => c == muted);
        await Expect(Row(page, Ferns).Locator(".fact.due-today"))
            .ToHaveCountAsync(1);

        if (width < 600)
        {
            var problems = await page.EvaluateAsync<string[]>(
                PhoneLayoutTests.Problems);
            Assert.True(problems.Length == 0, string.Join("; ", problems));
            var height = (await row.BoundingBoxAsync())!.Height;
            Assert.True(height <= 100, $"the row is {height}px high");
        }

        await check.ClickAsync();
        await Expect(row).ToHaveCountAsync(0);
        await Expect(page.Locator(".notice"))
            .ToContainTextAsync("Complete item");
        await Named(page.Locator(".notice"), "Undo").ClickAsync();
        await Expect(row).ToHaveCountAsync(1);
    }

    [PlaywrightTheory]
    [InlineData(1280)]
    [InlineData(375)]
    public async Task Menu_MovesOneOccurrence_OfARepeatingItem(int width)
    {
        await using var host = await BrowserHost.StartAsync();
        var (ferns, _) = await SeedAsync(host);
        var before = await ItemAsync(host, ferns);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, width);
        var row = Row(page, Ferns);
        var menu = Menu(row);
        await Expect(menu).ToBeHiddenAsync();

        if (width < 600)
        {
            await DateButton(row, Ferns).TapAsync();
        }
        else
        {
            await DateButton(row, Ferns).ClickAsync();
        }

        await Expect(menu).ToBeVisibleAsync();
        await Expect(Choice(row, "Clear")).ToHaveCountAsync(0);
        foreach (var name in new[]
        {
            "Today", "Tomorrow", "This weekend", "Next week", "Set",
        })
        {
            await Expect(Choice(row, name)).ToBeVisibleAsync();
        }

        await Expect(menu.GetByLabel("Pick a date")).ToBeVisibleAsync();
        var box = (await menu.BoundingBoxAsync())!;
        Assert.True(
            box.X >= 0 && box.X + box.Width <= width,
            $"the menu is at {box.X} and {box.Width}px wide");
        if (width < 600)
        {
            var problems = await page.EvaluateAsync<string[]>(
                PhoneLayoutTests.Problems);
            Assert.True(problems.Length == 0, string.Join("; ", problems));
            await Choice(row, "Tomorrow").TapAsync();
        }
        else
        {
            await Choice(row, "Tomorrow").ClickAsync();
        }

        await Expect(menu).ToBeHiddenAsync();
        await Expect(page.Locator(".notice")).ToContainTextAsync("Reschedule");
        await Expect(row.Locator(".facts"))
            .ToContainTextAsync("due Tomorrow 08:00");
        var moved = await ItemAsync(host, ferns);
        Assert.Equal(Today().AddDays(1), moved.DueDate);
        Assert.Equal(before.DueTime, moved.DueTime);
        Assert.Equal(
            before.Recurrence!.Rule.ToString(),
            moved.Recurrence!.Rule.ToString());
        Assert.Equal(before.Recurrence.Mode, moved.Recurrence.Mode);
        Assert.Equal(before.Recurrence.Anchor, moved.Recurrence.Anchor);
        Assert.Equal(before.OccurrenceDate, moved.OccurrenceDate);
        Assert.Equal(
            before.Reminders.Select(r => r.Offset),
            moved.Reminders.Select(r => r.Offset));

        await Named(page.Locator(".notice"), "Undo").ClickAsync();
        await Expect(page.Locator(".notice")).ToContainTextAsync("Undone");
        Assert.Equal(before.DueDate, (await ItemAsync(host, ferns)).DueDate);
    }

    [PlaywrightFact]
    public async Task Menu_WorksByKeyboard_AndClosesOnEscapeOrAClickOutside()
    {
        await using var host = await BrowserHost.StartAsync();
        var (_, parcel) = await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, 1280);
        var row = Row(page, Parcel);
        var button = DateButton(row, Parcel);
        var menu = Menu(row);

        // Escape closes it and gives the focus back to its button.
        await button.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(menu).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(menu).ToBeHiddenAsync();
        await Expect(button).ToBeFocusedAsync();

        // A click outside closes it, and changes nothing.
        await button.ClickAsync();
        await Expect(menu).ToBeVisibleAsync();
        await page.Locator("h1").ClickAsync();
        await Expect(menu).ToBeHiddenAsync();
        Assert.False(await IsOpenAsync(menu));
        await Expect(page.Locator(".notice")).ToHaveCountAsync(0);

        // Tab moves from the button into the menu; Enter picks.
        await button.FocusAsync();
        await page.Keyboard.PressAsync("Space");
        await Expect(menu).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(Choice(row, "Today")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(Choice(row, "Tomorrow")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(Choice(row, "This weekend")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(menu).ToBeHiddenAsync();
        await Expect(page.Locator(".notice")).ToContainTextAsync("Reschedule");
        var weekend = QuickDates.For(Today())
            .Single(c => c.Name == "This weekend")
            .Date;
        Assert.Equal(weekend, (await ItemAsync(host, parcel)).DueDate);

        // Pick a date, then Clear, which a plain item offers.
        await Expect(button).ToBeEnabledAsync();
        await button.ClickAsync();
        var picked = Today().AddDays(40);
        await menu.GetByLabel("Pick a date")
            .FillAsync(picked.ToString("yyyy-MM-dd"));
        await Choice(row, "Set").ClickAsync();
        await Expect(menu).ToBeHiddenAsync();
        await Expect(row.Locator(".facts"))
            .ToContainTextAsync(Plain.Absolute(picked, Today()));
        Assert.Equal(picked, (await ItemAsync(host, parcel)).DueDate);

        await Expect(button).ToBeEnabledAsync();
        await button.ClickAsync();
        await Choice(row, "Clear").ClickAsync();
        await Expect(page.Locator(".notice")).ToContainTextAsync("Clear");
        await Expect(row.Locator(".facts")).Not.ToContainTextAsync("due");
        Assert.Null((await ItemAsync(host, parcel)).DueDate);
    }

    [PlaywrightFact]
    public async Task Inbox_RowsHaveTheMenu_AndOrganizeOnDemand()
    {
        await using var host = await BrowserHost.StartAsync();
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
            db.Source = "seed";
            db.Description = "Invented data for the row test";
            db.Items.Add(new Item("Look up bike tyre sizes"));
            await db.SaveChangesAsync();
        }

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host, 375);
        await InboxDisclosureTests.OpenInboxAsync(page);
        const string Title = "Look up bike tyre sizes";
        var row = Row(page, Title);

        // One line: the check, the title and the two small buttons.
        var tops = await row.EvaluateAsync<double[]>(
            """
            e => [...e.querySelectorAll(
                ':scope > form.inline > button, :scope > a,'
                + ' .when-button, .organize-toggle')]
              .map(c => {
                const box = c.getBoundingClientRect();
                return (box.top + box.bottom) / 2;
              })
            """);
        Assert.Equal(4, tops.Length);
        Assert.True(
            tops.Max() - tops.Min() < 4,
            "the row's controls are not on one line: "
            + string.Join(", ", tops));
        await Expect(row.GetByLabel("List")).ToBeHiddenAsync();

        await DateButton(row, Title).TapAsync();
        await Choice(row, "Next week").TapAsync();
        await Expect(page.Locator(".notice")).ToContainTextAsync("Reschedule");
        var monday = QuickDates.For(Today()).Single(c => c.Name == "Next week");
        await Expect(row.Locator(".facts"))
            .ToContainTextAsync(Plain.Day(monday.Date, Today()));
        await Expect(row).ToHaveCountAsync(1);
    }
}
