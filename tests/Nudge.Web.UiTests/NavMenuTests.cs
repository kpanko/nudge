using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Nudge.Web.Auth;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// The header's menu and, on a phone, More in the bottom bar, in the
/// browser (menus.js): each opens on a click, one at a time, and
/// closes on Escape, a click outside it, or a link in it, on a page
/// that updates in place (the navigation is live there) and on a
/// static one. Invented data only.
/// </summary>
public sealed class NavMenuTests
{
    private static readonly Regex Active = new("(^| )active( |$)");

    private static ILocator Button(
        IPage page,
        string name)
    {
        return page.GetByRole(
            AriaRole.Button,
            new PageGetByRoleOptions { Name = name, Exact = true });
    }

    private static ILocator Link(
        ILocator scope,
        string name)
    {
        return scope.GetByRole(
            AriaRole.Link,
            new LocatorGetByRoleOptions { Name = name });
    }

    [PlaywrightFact]
    public async Task Phone_MoreOpensTheRestAboveTheBar()
    {
        await using var host = await BrowserHost.StartAsync();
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
        await page.GotoAsync("/today");
        await BrowserHost.WaitUntilLiveAsync(page);

        var more = Button(page, "More");
        var panel = page.Locator("#more-views");
        await Expect(panel).ToBeHiddenAsync();
        // Changes is in the header's menu, not in the bar.
        await Expect(Link(page.Locator("nav.views"), "Changes"))
            .ToHaveCountAsync(0);

        await more.ClickAsync();
        await Expect(more).ToHaveAttributeAsync("aria-expanded", "true");
        foreach (var name in new[]
        {
            "Waiting", "Someday", "Review", "Notifications",
        })
        {
            await Expect(Link(panel, name)).ToBeInViewportAsync(
                new LocatorAssertionsToBeInViewportOptions { Ratio = 1 });
        }
        Assert.True(
            await page.EvaluateAsync<bool>(
                "() => document.querySelector('#more-views')"
                + ".getBoundingClientRect().bottom <= document"
                + ".querySelector('nav.views').getBoundingClientRect().top"),
            "the views behind More cover the bar");

        // Escape closes it and leaves focus on More.
        await page.Keyboard.PressAsync("Escape");
        await Expect(panel).ToBeHiddenAsync();
        await Expect(more).ToBeFocusedAsync();

        // So does a tap outside it.
        await more.ClickAsync();
        await Expect(panel).ToBeVisibleAsync();
        await page.Locator("h1").ClickAsync();
        await Expect(panel).ToBeHiddenAsync();

        // One menu at a time.
        await more.ClickAsync();
        await Button(page, "Menu").ClickAsync();
        await Expect(page.Locator("#account-menu")).ToBeVisibleAsync();
        await Expect(panel).ToBeHiddenAsync();
        await Button(page, "Menu").ClickAsync();
        await Expect(page.Locator("#account-menu")).ToBeHiddenAsync();

        // A view in it goes there, closes it, and marks More.
        await more.ClickAsync();
        await Link(panel, "Waiting").ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Waiting for");
        await Expect(panel).ToBeHiddenAsync();
        await Expect(more).ToHaveClassAsync(Active);

        // The same on a static page.
        await more.ClickAsync();
        await Link(panel, "Someday").ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Someday/maybe");
        await Expect(panel).ToBeHiddenAsync();

        // A main view is a tap away.
        await Link(page.Locator("nav.views"), "Inbox").ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Inbox");
        await Expect(more).Not.ToHaveClassAsync(Active);
    }

    // Half a window, between a phone and a laptop: nothing is cut off,
    // and the last views are behind More, opening below it.
    [PlaywrightTheory]
    [InlineData(641)]
    [InlineData(800)]
    [InlineData(960)]
    [InlineData(1240)]
    public async Task HalfAWindow_NothingInTheHeaderIsCutOff(int width)
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = new ViewportSize { Width = width, Height = 700 },
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/today");
        await BrowserHost.WaitUntilLiveAsync(page);

        var whole = new LocatorAssertionsToBeInViewportOptions { Ratio = 1 };
        var nav = page.Locator("nav.views");
        foreach (var name in new[]
        {
            "Search", "Today", "Inbox", "Next", "Projects",
        })
        {
            await Expect(Link(nav, name)).ToBeInViewportAsync(whole);
        }

        await Expect(Button(page, "Menu")).ToBeInViewportAsync(whole);
        var box = await page.Locator(".quick-add input[type=text]")
            .BoundingBoxAsync();
        Assert.True(box!.Width > 180, $"the add box is {box.Width} wide");
        Assert.Equal(
            width,
            await page.EvaluateAsync<int>(
                "() => document.documentElement.scrollWidth"));

        await Button(page, "More").ClickAsync();
        foreach (var name in new[]
        {
            "Waiting", "Someday", "Review", "Notifications",
        })
        {
            await Expect(Link(page.Locator("#more-views"), name))
                .ToBeInViewportAsync(whole);
        }
    }

    [PlaywrightFact]
    public async Task Desktop_MenuHoldsChangesAndSignOut()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = new ViewportSize { Width = 1280, Height = 800 },
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/projects");

        // Every view stands in the row; More is for a phone.
        var nav = page.Locator("nav.views");
        await Expect(Button(page, "More")).ToBeHiddenAsync();
        foreach (var name in new[]
        {
            "Today", "Inbox", "Next", "Projects",
            "Waiting", "Someday", "Review", "Notifications",
        })
        {
            await Expect(Link(nav, name)).ToBeVisibleAsync();
        }

        var menu = page.Locator("#account-menu");
        await Expect(menu).ToBeHiddenAsync();
        await Button(page, "Menu").ClickAsync();
        await Expect(Link(menu, "Changes")).ToBeVisibleAsync();
        await Expect(Link(menu, "Phones")).ToBeVisibleAsync();
        await Expect(Link(menu, "API keys")).ToBeVisibleAsync();
        await Expect(Button(page, "Keyboard shortcuts")).ToBeVisibleAsync();
        var agent = Link(menu, "Planning agent");
        await Expect(agent).ToBeVisibleAsync();
        await Expect(agent).ToHaveAttributeAsync(
            "href",
            PlanningAgentLink.Default);
        await Expect(agent).ToHaveAttributeAsync("target", "_blank");
        await Expect(Button(page, "Sign out")).ToBeVisibleAsync();

        // Focus moving out of it closes it; Escape is then left to
        // the page.
        await Expect(Button(page, "Menu")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(Link(menu, "Changes")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(Link(menu, "Phones")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(Link(menu, "API keys")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(Button(page, "Keyboard shortcuts")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(agent).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Tab");
        await Expect(menu).ToBeHiddenAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(Button(page, "Menu")).Not.ToBeFocusedAsync();

        await Button(page, "Menu").ClickAsync();
        await Link(menu, "Changes").ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Changes");
        await Expect(menu).ToBeHiddenAsync();

        await Button(page, "Menu").ClickAsync();
        await Button(page, "Sign out").ClickAsync();
        await page.WaitForURLAsync(
            url => new Uri(url).AbsolutePath
                == OwnerAuthentication.SignedOutPath);
    }
}
