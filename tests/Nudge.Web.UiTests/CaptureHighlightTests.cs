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
            "Added 'eat a snack' to the inbox, due ");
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
        await Expect(notice).ToContainTextAsync("Added 'friday night dinner'");
        var plain = await ItemAsync(host, "friday night dinner");
        Assert.Null(plain.DueDate);
        Assert.Null(plain.Recurrence);

        // The dismissal went with the text it was sent with.
        await field.PressSequentiallyAsync("tomorrow x");
        await Expect(date).ToHaveTextAsync("tomorrow");
    }

    /// <summary>The same at the end of the line: words after a title
    /// are read and highlighted as soon as they are typed, and a
    /// backspace right after them keeps them as text.</summary>
    private static async Task EndWordsAsync(
        IPage page,
        BrowserHost host,
        ILocator field,
        ILocator notice)
    {
        var date = page.Locator(".capture-date:not(.pending)");
        var pending = page.Locator(".capture-date.pending");

        await field.PressSequentiallyAsync("eat a snack every friday");
        await Expect(date).ToHaveTextAsync("every friday");
        await Expect(pending).ToHaveCountAsync(0);
        await field.PressAsync("Enter");
        await Expect(notice).ToContainTextAsync(
            "Added 'eat a snack' to the inbox, due ");
        await Expect(field).ToHaveValueAsync("");
        var parsed = await ItemAsync(host, "eat a snack");
        Assert.NotNull(parsed.DueDate);
        Assert.NotNull(parsed.Recurrence);

        await field.PressSequentiallyAsync("Plan for monday ");
        await Expect(date).ToHaveTextAsync("monday");
        await field.PressAsync("Backspace");
        await Expect(date).ToHaveCountAsync(0);
        await Expect(field).ToHaveValueAsync("Plan for monday ");
        await field.PressAsync("Enter");
        await Expect(field).ToHaveValueAsync("");
        await Expect(notice).ToContainTextAsync("Added 'Plan for monday'");
        var plain = await ItemAsync(host, "Plan for monday");
        Assert.Null(plain.DueDate);
        Assert.Null(plain.Recurrence);

        // The dismissal went with the text it was sent with.
        await field.PressSequentiallyAsync("call mom tomorrow");
        await Expect(date).ToHaveTextAsync("tomorrow");

        // With words at both ends, only the end is read, and the
        // start stays in the title.
        await field.FillAsync("");
        await field.PressSequentiallyAsync("tomorrow Call mom every week");
        await Expect(date).ToHaveTextAsync("every week");
        await Expect(pending).ToHaveCountAsync(0);
        await field.PressAsync("Enter");
        await Expect(field).ToHaveValueAsync("");
        var both = await ItemAsync(host, "tomorrow Call mom");
        Assert.NotNull(both.Recurrence);

        // With the end dismissed, words typed at the start stay in
        // the title too.
        await field.PressSequentiallyAsync("Plan for sunday");
        await field.PressAsync("Backspace");
        await Expect(date).ToHaveCountAsync(0);
        await field.PressAsync("Home");
        await field.PressSequentiallyAsync("tomorrow ");
        await Expect(date).ToHaveCountAsync(0);
        await field.PressAsync("Enter");
        await Expect(field).ToHaveValueAsync("");
        var dismissed = await ItemAsync(host, "tomorrow Plan for sunday");
        Assert.Null(dismissed.DueDate);
        Assert.Null(dismissed.Recurrence);

        // With the start dismissed, words typed at the end are read,
        // and a backspace after them dismisses them in turn.
        await field.PressSequentiallyAsync("friday ");
        await field.PressAsync("Backspace");
        await Expect(pending).ToHaveCountAsync(0);
        await field.PressSequentiallyAsync("dinner tomorrow");
        await Expect(date).ToHaveTextAsync("tomorrow");
        await field.PressAsync("Enter");
        await Expect(field).ToHaveValueAsync("");
        var atEnd = await ItemAsync(host, "friday dinner");
        Assert.NotNull(atEnd.DueDate);
        Assert.Null(atEnd.Recurrence);

        await field.PressSequentiallyAsync("friday ");
        await field.PressAsync("Backspace");
        await field.PressSequentiallyAsync("lunch next monday");
        await Expect(date).ToHaveTextAsync("next monday");
        await field.PressAsync("Backspace");
        await Expect(date).ToHaveCountAsync(0);
        await Expect(field).ToHaveValueAsync("friday lunch next monday");
        await field.PressAsync("Enter");
        await Expect(field).ToHaveValueAsync("");
        var keptAtEnd = await ItemAsync(host, "friday lunch next monday");
        Assert.Null(keptAtEnd.DueDate);
        Assert.Null(keptAtEnd.Recurrence);
    }

    [PlaywrightFact]
    public async Task QuickAdd_ReadsTheWordsAtTheEnd()
    {
        await using var host = await BrowserHost.StartAsync();
        await PhoneLayoutTests.SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await page.GotoAsync("/projects");

        await EndWordsAsync(
            page,
            host,
            page.GetByLabel("Capture to inbox"),
            page.Locator(".notice"));
    }

    [PlaywrightFact]
    public async Task Inbox_ReadsTheWordsAtTheEnd()
    {
        await using var host = await BrowserHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await InboxDisclosureTests.OpenInboxAsync(page);

        await EndWordsAsync(
            page,
            host,
            page.GetByLabel("Capture"),
            page.Locator(".notice.in-place"));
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

    // The browser's side of CapturePhraseTests' table: the same kind
    // of lines, typed into the box, highlight the words the server
    // reads as a date (or none), and mark words with no title yet as
    // pending. Expected values are the .NET pattern's.
    [PlaywrightFact]
    public async Task Highlight_AgreesWithTheServer()
    {
        await using var host = await BrowserHost.StartAsync();
        await PhoneLayoutTests.SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var page = await OpenAsync(browser, host);
        await page.GotoAsync("/projects");
        var field = page.GetByLabel("Capture to inbox");
        var date = page.Locator(".capture-date:not(.pending)");
        var pending = page.Locator(".capture-date.pending");

        foreach (var (typed, words, waiting) in new (string, string?, string?)[]
        {
            ("every week on friday task", "every week on friday", null),
            ("every week on friday ", "every week", null),
            ("  EVERY  Friday eat", "EVERY  Friday", null),
            ("every friday ", null, "every friday"),
            ("tomorrow\t ", null, "tomorrow"),
            ("fridays off", null, null),
            ("\u0085friday buy", null, null),
            ("\uFEFFfriday buy", null, null),
            ("friday \u0085", null, null),
            ("friday \uFEFF", null, null),
            ("friday \u00A0buy", null, null),
            ("every wee\u212A buy", null, null),
            ("call mom every wee\u212A", null, null),
            ("call mom every other friday", null, null),
            ("call mom the day after tomorrow", null, null),
            ("pay every 3 weeks friday", null, null),
            ("pay 3.5 friday", "friday", null),
            ("call mom next friday", "next friday", null),
            ("call mom on Next Friday ", "on Next Friday", null),
            ("next friday call mom", null, null),
            ("tomorrow Call mom every week", "every week", null),
            ("Shop Black Friday", null, null),
            ("Plan for Monday", "Monday", null),
            ("eat a snack every friday", "every friday", null),
            ("pay every week on Friday \t", "every week on Friday", null),
            ("call Mom on Friday", "on Friday", null),
            ("tomorrow call mom friday", "friday", null),
            ("every friday", null, null),
            ("call mom friday night", null, null),
            ("call mom \u0085 friday", null, null),
            ("\uFEFF friday", null, null),
        })
        {
            await field.FillAsync(typed);

            if (words is null)
            {
                await Expect(date).ToHaveCountAsync(0);
            }
            else
            {
                await Expect(date).ToHaveTextAsync(words);
            }

            if (waiting is null)
            {
                await Expect(pending).ToHaveCountAsync(0);
            }
            else
            {
                await Expect(pending).ToHaveTextAsync(waiting);
            }
        }

        // A dismissal covers whole words only: "every week" dismissed
        // does not keep "every weekday" as text.
        await field.FillAsync("");
        await field.PressSequentiallyAsync("every week ");
        await field.PressAsync("Backspace");
        await Expect(pending).ToHaveCountAsync(0);
        await field.FillAsync("every weekday standup");
        await Expect(date).ToHaveTextAsync("every weekday");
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
