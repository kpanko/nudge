using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>The API keys page in the browser: a key is made, copied
/// and revoked, each step saying that it happened.</summary>
public sealed class ApiKeysTests
{
    [PlaywrightFact]
    public async Task AKey_IsMadeOnce_Copied_AndRevoked()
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
                Permissions = ["clipboard-read", "clipboard-write"],
                ViewportSize = new ViewportSize { Width = 1280, Height = 800 },
            });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/projects");
        await page.GetByRole(
            AriaRole.Button,
            new() { Name = "Menu", Exact = true }).ClickAsync();
        await page.GetByRole(
            AriaRole.Link,
            new() { Name = "API keys", Exact = true }).ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("API keys");

        await page.GetByLabel("What is the key for?").FillAsync("invented");
        // A double click must not send the form twice: the second
        // answer, a refusal, would hide the key. As on a slow computer,
        // where the second click comes before any timer.
        var posts = 0;
        page.Request += (_, request) =>
        {
            if (request.Method == "POST" && request.Url.EndsWith("/keys"))
            {
                posts++;
            }
        };
        var cdp = await context.NewCDPSessionAsync(page);
        await cdp.SendAsync(
            "Emulation.setCPUThrottlingRate",
            new Dictionary<string, object> { ["rate"] = 6 });
        await page.GetByRole(
            AriaRole.Button,
            new() { Name = "Create key" }).DblClickAsync();

        var key = page.Locator("#new-key");
        await Expect(key).ToBeVisibleAsync();
        await Expect(page.Locator("form .error:not([hidden])")).ToHaveCountAsync(0);
        Assert.Equal(1, posts);
        await cdp.SendAsync(
            "Emulation.setCPUThrottlingRate",
            new Dictionary<string, object> { ["rate"] = 1 });
        var copy = page.Locator("[data-copy='new-key']");
        await copy.ClickAsync();
        await Expect(copy).ToHaveTextAsync("Copied");
        Assert.Equal(
            await key.InputValueAsync(),
            await page.EvaluateAsync<string>(
                "() => navigator.clipboard.readText()"));
        await Expect(copy).ToHaveTextAsync("Copy key");

        // Revoking asks first.
        var row = page.Locator("tr[data-key='invented']");
        var revoke = row.GetByRole(
            AriaRole.Button,
            new() { Name = "Revoke invented", Exact = true });
        await Expect(revoke).ToBeHiddenAsync();
        await row.Locator("summary").ClickAsync();
        await revoke.ClickAsync();

        await Expect(page.Locator(".notice"))
            .ToContainTextAsync("Revoked invented.");
        await Expect(row).ToHaveCountAsync(0);
        await Expect(key).ToHaveCountAsync(0);
    }

    [PlaywrightFact]
    public async Task Create_WithNoAnswer_SaysToReload()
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
            });
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/keys");
        await page.RouteAsync("**/keys", route => route.AbortAsync());
        var said = page.Locator("[data-unanswered]");

        await page.GetByLabel("What is the key for?").FillAsync("invented");
        var failed = new TaskCompletionSource();
        page.RequestFailed += (_, _) => failed.TrySetResult();
        await page.GetByRole(
            AriaRole.Button,
            new() { Name = "Create key" }).ClickAsync();
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Expect(said).ToBeHiddenAsync();
        await page.Clock.RunForAsync(11_000);

        await Expect(said).ToBeVisibleAsync();
    }
}
