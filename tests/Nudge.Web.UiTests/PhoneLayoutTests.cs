using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Data;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// Every view at phone size (375x812), on invented data that includes
/// a long unbroken title: nothing scrolls sideways, the header is one
/// row, the views are a bar of six along the foot of the screen that
/// covers nothing, and buttons and fields are large enough to touch.
/// </summary>
public sealed class PhoneLayoutTests
{
    /// <summary>What is wrong with the page, one line each.</summary>
    internal const string Problems = """
        () => {
          const problems = [];
          const root = document.documentElement;
          if (root.scrollWidth > root.clientWidth) {
            problems.push(
              `page is ${root.scrollWidth}px wide in ${root.clientWidth}`);
          }

          const box = e => e.getBoundingClientRect();
          const middle = e => (box(e).top + box(e).bottom) / 2;
          const brand = document.querySelector('header .brand');
          const menu = document.querySelector('header .menu-button');
          if (Math.abs(middle(brand) - middle(menu)) > 2) {
            problems.push('brand and menu are on different rows');
          }
          if (box(document.querySelector('header.top')).height > 64) {
            problems.push('header is over 64px high');
          }

          // The views: a bar of six at the foot of the screen.
          const nav = document.querySelector('nav.views');
          const bar = [...nav.querySelectorAll(':scope > a, .more')];
          if (bar.length !== 6) {
            problems.push(`${bar.length} items in the bottom bar`);
          }
          if (new Set(bar.map(a => Math.round(box(a).top))).size !== 1) {
            problems.push('bottom bar items wrap');
          }
          for (const item of bar) {
            if (item.scrollWidth > item.clientWidth) {
              problems.push(`${item.textContent.trim()} is cut off`);
            }
          }
          if (Math.abs(box(nav).bottom - window.innerHeight) > 1
            || box(nav).left !== 0
            || Math.abs(box(nav).right - root.clientWidth) > 1) {
            problems.push('bottom bar is not along the foot');
          }
          const version = document.querySelector('footer.version');
          if (box(version).bottom > box(nav).top + 1) {
            problems.push('build is behind the bottom bar');
          }
          const notice = document.querySelector('main > .notice');
          if (notice && notice.getClientRects().length
            && box(notice).bottom > box(nav).top + 1) {
            problems.push('notice is behind the bottom bar');
          }

          const controls = document.querySelectorAll(
            'button, select, textarea, summary, nav.views a,'
            + ' .facts > a.fact, input:not([type=hidden])');
          for (const control of controls) {
            if (!control.getClientRects().length) {
              continue;
            }
            const target = control.type === 'checkbox'
              ? control.closest('label')
              : control;
            if (box(target).height < 44) {
              const name = control.name || control.textContent.trim();
              problems.push(
                `${control.tagName} ${name}: ${box(target).height}px high`);
            }
          }

          // The end of the page comes to rest above the bar (an open
          // dialog covers both, and holds the page still).
          if (!document.querySelector('dialog[open]')) {
            const at = window.scrollY;
            window.scrollTo(0, root.scrollHeight);
            const main = document.querySelector('main');
            if (box(main).bottom > box(nav).top + 1) {
              problems.push('end of the page is behind the bottom bar');
            }
            window.scrollTo(0, at);
          }
          return problems;
        }
        """;

    /// <summary>Each view, and which item of the bottom bar is marked
    /// on it: More for the views behind it, none for Changes, which is
    /// in the header's menu.</summary>
    private static readonly (string Path, string? Active)[] Views =
    [
        ("/", "Today"),
        ("/search", "Search"),
        ("/search?q=the", "Search"),
        ("/today", "Today"),
        ("/inbox", "Inbox"),
        ("/next", "Next"),
        ("/projects", "Projects"),
        ("/waiting", "More"),
        ("/someday", "More"),
        ("/review", "More"),
        ("/missed", "More"),
        ("/changes", null),
    ];

    [PlaywrightFact]
    public async Task EveryView_FitsAPhone()
    {
        await using var host = await BrowserHost.StartAsync();
        var (itemId, projectId) = await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = new ViewportSize { Width = 375, Height = 812 },
                IsMobile = true,
                HasTouch = true,
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Today");

        foreach (var (path, active) in Views)
        {
            await page.GotoAsync(path);
            var marked = page.Locator(
                "nav.views > a.active, nav.views > .more.active");
            if (active is null)
            {
                await Expect(marked).ToHaveCountAsync(0);
            }
            else
            {
                // Only Today, Inbox and More (for Missed) may carry a
                // count after their name.
                var count = active is "Today" or "Inbox" or "More"
                    ? @"(\d+\s*)?"
                    : "";
                await Expect(marked)
                    .ToHaveTextAsync(new Regex($@"^\s*{active}\s*{count}$"));
            }

            await ExpectFitsAsync(page, path);
        }

        foreach (var path in new[]
        {
            $"/items/{itemId}",
            $"/projects/{projectId}",
            "/next?change=1",
        })
        {
            await page.GotoAsync(path);
            await ExpectFitsAsync(page, path);
        }

        await Expect(page.Locator(".notice")).ToBeVisibleAsync();
    }

    // The phone layout shows each change as a card, without the
    // header row; a screen reader must still hear each column's name.
    [PlaywrightFact]
    public async Task Changes_KeepTheirColumnNames_ForAssistiveTechnology()
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = new ViewportSize { Width = 375, Height = 812 },
                IsMobile = true,
                HasTouch = true,
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/changes");

        var table = page.GetByRole(AriaRole.Table);
        await Expect(table).ToHaveCountAsync(1);
        foreach (var name in new[] { "When", "What", "By" })
        {
            await Expect(
                    table.GetByRole(
                        AriaRole.Columnheader,
                        new() { Name = name, Exact = true }))
                .ToHaveCountAsync(1);
        }

        await Expect(table.GetByRole(AriaRole.Cell).First)
            .ToBeVisibleAsync();
        Assert.True(
            await page.EvaluateAsync<bool>(
                "() => document.querySelector('.changes thead')"
                + ".getBoundingClientRect().height <= 1"),
            "the header row is in sight");
    }

    private static async Task ExpectFitsAsync(
        IPage page,
        string path)
    {
        var problems = await page.EvaluateAsync<string[]>(Problems);
        Assert.True(
            problems.Length == 0,
            $"{path}: {string.Join("; ", problems)}");
    }

    /// <summary>Invented items of every kind the views show.</summary>
    internal static async Task<(Guid Item, Guid Project)> SeedAsync(
        BrowserHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the phone layout test";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var home = new Project("Home repairs");
        var kitchen = new Project("Repaint the kitchen", home);
        var trip = new Project("Plan the lake trip");
        db.Projects.AddRange(home, kitchen, trip);

        var calls = new Context("calls");
        var errands = new Context("errands");
        db.Contexts.AddRange(calls, errands);

        db.Items.Add(new Item("Idea for the garden shed"));
        db.Items.Add(new Item("Look up bike tyre sizes"));
        db.Items.Add(new Item("Unbroken".PadRight(90, 'x')));

        var main = new Item("Call the dentist to move the check-up")
        {
            State = ItemState.NextAction,
            Project = kitchen,
            Priority = Priority.High,
            Notes = "Ask for a morning slot.",
        };
        main.AddContext(calls);
        main.AddContext(errands);
        main.SetDue(today.AddDays(-2));
        main.AddReminder(Reminder.FromDue(TimeSpan.FromHours(9)));
        db.Items.Add(main);

        var bins = new Item("Put the bins out")
        {
            State = ItemState.NextAction,
        };
        bins.SetDue(today);
        bins.Repeat(
            RecurrenceRule.Parse("FREQ=WEEKLY;BYDAY=FR"),
            RecurrenceMode.FixedSchedule,
            today);
        db.Items.Add(bins);

        db.Items.Add(
            new Item("Hear from the insurer")
            {
                State = ItemState.WaitingFor,
                Project = home,
            });
        db.Items.Add(
            new Item("Try pottery classes")
            {
                State = ItemState.Someday,
            });
        await db.SaveChangesAsync();
        return (main.Id, kitchen.Id);
    }
}
