using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Web.Auth;
using Nudge.Web.Data;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// The capture boxes show which words they read as a date, and a
/// backspace right after them keeps them as text: the header's
/// quick-add, a posted form, and the inbox's capture, in place. All
/// on invented data.
/// </summary>
public sealed class CaptureHighlightTests
{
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

    private static async Task<Nudge.Core.Item> ItemAsync(
        BrowserHost host,
        string title)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        return await db.Items.SingleAsync(i => i.Title == title);
    }

    private static async Task<int> CountAsync(
        BrowserHost host,
        string title)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        return await db.Items.CountAsync(i => i.Title == title);
    }

    /// <summary>Types, highlights, sends with the words read as a
    /// date, then dismisses them with a backspace and sends again.
    /// </summary>
    private static async Task HighlightAndDismissAsync(
        IPage page,
        BrowserHost host,
        ILocator field,
        ILocator notice)
    {
        var date = page.Locator(".capture-date:not(.pending)");
        var pending = page.Locator(".capture-date.pending");

        await field.PressSequentiallyAsync("every friday ");
        await Expect(pending).ToHaveTextAsync("every friday");
        await Expect(date).ToHaveCountAsync(0);
        await field.PressSequentiallyAsync("eat a snack");
        await Expect(date).ToHaveTextAsync("every friday");

        await field.PressAsync("Enter");
        await Expect(notice).ToContainTextAsync(
            "Create item 'eat a snack', due ");
        await Expect(field).ToHaveValueAsync("");
        await Expect(date).ToHaveCountAsync(0);
        var parsed = await ItemAsync(host, "eat a snack");
        Assert.NotNull(parsed.DueDate);
        Assert.NotNull(parsed.Recurrence);

        await field.PressSequentiallyAsync("friday ");
        await Expect(pending).ToHaveTextAsync("friday");
        await field.PressAsync("Backspace");
        await Expect(pending).ToHaveCountAsync(0);
        await Expect(field).ToHaveValueAsync("friday ");

        await field.PressSequentiallyAsync("night dinner");
        await Expect(date).ToHaveCountAsync(0);
        await field.PressAsync("Enter");
        await Expect(field).ToHaveValueAsync("");
        await Expect(notice).ToContainTextAsync("Create item");
        var plain = await ItemAsync(host, "friday night dinner");
        Assert.Null(plain.DueDate);
        Assert.Null(plain.Recurrence);

        // The dismissal went with the text it was sent with.
        await field.PressSequentiallyAsync("tomorrow x");
        await Expect(date).ToHaveTextAsync("tomorrow");
    }

    [PlaywrightFact]
    public async Task QuickAdd_ShowsTheWords_AndBackspaceDismissesThem()
    {
        await using var host = await BrowserHost.StartAsync();
        await PhoneLayoutTests.SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await page.GotoAsync("/projects");

        await HighlightAndDismissAsync(
            page,
            host,
            page.GetByLabel("Capture to inbox"),
            page.Locator(".notice"));
    }

    [PlaywrightFact]
    public async Task Inbox_ShowsTheWords_AndBackspaceDismissesThem()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await InboxDisclosureTests.OpenInboxAsync(page);

        await HighlightAndDismissAsync(
            page,
            host,
            page.GetByLabel("Capture"),
            page.Locator(".notice.in-place"));
    }

    // A refusal keeps the text and its dismissal, so that sending it
    // again keeps the words as text. The refusal here is an owner
    // changed in the configuration, which shuts out an open page.
    [PlaywrightFact]
    public async Task Inbox_RefusedCapture_KeepsTheDismissal()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await InboxDisclosureTests.OpenInboxAsync(page);
        var field = page.GetByLabel("Capture");
        var configuration = host.Services.GetRequiredService<IConfiguration>();
        const string Title = "friday night dinner";

        await field.PressSequentiallyAsync("friday ");
        await field.PressAsync("Backspace");
        await field.PressSequentiallyAsync("night dinner");
        await Expect(page.Locator(".capture-date")).ToHaveCountAsync(0);
        configuration[OwnerSignIn.EmailSetting] = "someone@example.test";
        await field.PressAsync("Enter");

        await Expect(page.Locator("form.capture .error")).ToBeVisibleAsync();
        await Expect(field).ToHaveValueAsync(Title);
        await Expect(field).ToHaveAttributeAsync(
            "data-capture-dismissed",
            "friday");
        await Expect(page.Locator(".capture-date")).ToHaveCountAsync(0);
        Assert.Equal(0, await CountAsync(host, Title));

        configuration[OwnerSignIn.EmailSetting] = BrowserHost.OwnerEmail;
        await field.PressAsync("Enter");

        await Expect(field).ToHaveValueAsync("");
        var plain = await ItemAsync(host, Title);
        Assert.Null(plain.DueDate);
        Assert.Null(plain.Recurrence);
    }
}
