using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// The inbox at phone size (375x812), on invented data: each row's
/// processing controls stay hidden until that row is opened, work
/// from the keyboard, move the item, and a refusal stays in sight.
/// </summary>
public sealed class InboxDisclosureTests
{
    private const string First = "Idea for the garden shed";
    private const string Second = "Look up bike tyre sizes";

    private static ILocator Row(
        IPage page,
        string title)
    {
        return page.Locator(
            "li.item",
            new PageLocatorOptions { HasText = title });
    }

    private static ILocator Toggle(
        ILocator row,
        string title)
    {
        return row.GetByRole(
            AriaRole.Button,
            new LocatorGetByRoleOptions
            {
                Name = $"Organize '{title}'",
                Exact = true,
            });
    }

    private static ILocator DeferButton(ILocator row)
    {
        return row.Locator(".picker:has([name=deferUntil]) .picker-button");
    }

    private static ILocator Process(ILocator row)
    {
        return row.GetByRole(
            AriaRole.Button,
            new LocatorGetByRoleOptions { Name = "Process", Exact = true });
    }

    /// <summary>Opens the inbox and waits until it updates in place:
    /// the capture is closed until then, and the rows are drawn again
    /// as it opens, which would close a row opened before.</summary>
    public static async Task OpenInboxAsync(IPage page)
    {
        await page.GotoAsync("/inbox");
        await BrowserHost.WaitUntilLiveAsync(page);
    }

    private static async Task ExpectClosedAsync(ILocator row)
    {
        await Expect(row.Locator("select[name=list]")).ToBeHiddenAsync();
        await Expect(row.Locator("select[name=projectId]")).ToBeHiddenAsync();
        await Expect(DeferButton(row)).ToBeHiddenAsync();
        await Expect(row.Locator("button:text-is('Process')"))
            .ToBeHiddenAsync();
    }

    private static async Task ExpectOpenAsync(ILocator row)
    {
        await Expect(row.GetByLabel("List")).ToBeVisibleAsync();
        await Expect(row.GetByLabel("Project")).ToBeVisibleAsync();
        await Expect(DeferButton(row)).ToBeVisibleAsync();
        await Expect(Process(row)).ToBeVisibleAsync();
    }

    private static async Task ExpectFitsAsync(IPage page)
    {
        var problems = await page.EvaluateAsync<string[]>(
            PhoneLayoutTests.Problems);
        Assert.True(problems.Length == 0, string.Join("; ", problems));
    }

    private static async Task<IBrowserContext> PhoneAsync(
        IBrowser browser,
        BrowserHost host)
    {
        return await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ViewportSize = new ViewportSize { Width = 375, Height = 812 },
                IsMobile = true,
                HasTouch = true,
            });
    }

    [PlaywrightFact]
    public async Task Controls_OpenOneRowAtATime_AndFitAPhone()
    {
        await using var host = await BrowserHost.StartAsync();
        await PhoneLayoutTests.SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await PhoneAsync(browser, host);
        var page = await context.NewPageAsync();
        await OpenInboxAsync(page);
        await Expect(page.Locator("h1")).ToHaveTextAsync("Inbox");

        var first = Row(page, First);
        var second = Row(page, Second);
        await ExpectClosedAsync(first);
        await ExpectClosedAsync(second);
        await Expect(first.GetByRole(
                AriaRole.Button,
                new LocatorGetByRoleOptions
                {
                    Name = $"Complete '{First}'",
                    Exact = true,
                }))
            .ToBeVisibleAsync();
        await Expect(first.GetByRole(
                AriaRole.Link,
                new LocatorGetByRoleOptions { Name = First }))
            .ToBeVisibleAsync();
        await ExpectFitsAsync(page);

        // By keyboard: Tab from the title passes the date button and
        // reaches Organize, with a visible focus ring, and Enter opens
        // it.
        await first.GetByRole(
                AriaRole.Link,
                new LocatorGetByRoleOptions { Name = First })
            .FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(first.Locator(".when-button")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        var toggle = Toggle(first, First);
        await Expect(toggle).ToBeFocusedAsync();
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
        Assert.True(
            await toggle.EvaluateAsync<bool>(
                """
                e => e.matches(':focus-visible')
                  && getComputedStyle(e).outlineStyle === 'solid'
                  && parseFloat(getComputedStyle(e).outlineWidth) >= 2
                """),
            "the focused Organize shows no focus ring");
        await page.Keyboard.PressAsync("Enter");

        await ExpectOpenAsync(first);
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
        await ExpectClosedAsync(second);
        await ExpectFitsAsync(page);

        await page.Keyboard.PressAsync("Enter");
        await ExpectClosedAsync(first);
    }

    [PlaywrightFact]
    public async Task Processing_MovesTheItem()
    {
        await using var host = await BrowserHost.StartAsync();
        await PhoneLayoutTests.SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await PhoneAsync(browser, host);
        var page = await context.NewPageAsync();
        await OpenInboxAsync(page);

        var row = Row(page, First);
        await Toggle(row, First).ClickAsync();
        await row.GetByLabel("List").SelectOptionAsync("Someday");
        await Process(row).ClickAsync();

        await Expect(page.Locator(".notice"))
            .ToContainTextAsync($"Moved '{First}' to Someday/maybe.");
        await Expect(row).ToHaveCountAsync(0);
        await Expect(Row(page, Second)).ToHaveCountAsync(1);

        await page.GotoAsync("/someday");
        await Expect(Row(page, First)).ToHaveCountAsync(1);
    }

    [PlaywrightFact]
    public async Task RefusedProcess_StaysInSight_EvenWhenClosed()
    {
        await using var host = await BrowserHost.StartAsync();
        await PhoneLayoutTests.SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await PhoneAsync(browser, host);
        var page = await context.NewPageAsync();
        await OpenInboxAsync(page);

        var row = Row(page, First);
        await Toggle(row, First).ClickAsync();

        // The controls only offer good values, so give the list one it
        // does not offer. The page reads a field when it changes, as
        // choosing would tell it.
        await row.Locator("select[name=list]").EvaluateAsync(
            """
            e => {
              e.add(new Option('Nowhere', 'nowhere'));
              e.value = 'nowhere';
              e.dispatchEvent(new Event('change', { bubbles: true }));
            }
            """);
        await Process(row).ClickAsync();

        var error = row.Locator(".error");
        await Expect(error).ToHaveTextAsync("Choose a list, and a valid date.");
        await Expect(error).ToBeVisibleAsync();
        await Expect(row).ToHaveCountAsync(1);

        // Left open to correct, and only this row.
        await ExpectOpenAsync(row);
        await ExpectClosedAsync(Row(page, Second));

        // Closing the controls does not hide the refusal.
        await Toggle(row, First).ClickAsync();
        await ExpectClosedAsync(row);
        await Expect(error).ToBeVisibleAsync();
    }
}
