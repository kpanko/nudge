using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Data;
using Nudge.Web.Tests;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// The quiet line of an item's notes under its title in a list, on
/// invented data, at desktop (1280) and phone (375) width: plain text
/// with the Markdown taken out, one line cut short with an ellipsis,
/// and nothing for an item without notes.
/// </summary>
public sealed class NotesPreviewTests
{
    private const string Bulbs = "Buy headlight bulbs for the van";
    private const string Ferns = "Water the ferns";

    private const string BulbNotes =
        "**Low beam** is the [smaller one](https://example.test/b).\n"
        + "- Replace both sides at once, so they match in colour and "
        + "brightness, and keep the old pair in the glovebox as spares "
        + "for the long drive in the spring.";

    private static ILocator Row(
        IPage page,
        string title)
    {
        return page.Locator(
            "li.item",
            new PageLocatorOptions { HasText = title });
    }

    private static async Task SeedAsync(BrowserHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the notes preview test";
        db.Items.Add(new Item(Bulbs) { Notes = BulbNotes });
        db.Items.Add(new Item(Ferns));
        await db.SaveChangesAsync();
    }

    [PlaywrightTheory]
    [InlineData(1280)]
    [InlineData(375)]
    public async Task Rows_ShowOneQuietLineOfNotes(int width)
    {
        await using var host = await BrowserHost.StartAsync();
        await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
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
        await page.GotoAsync("/inbox");
        await BrowserHost.WaitUntilLiveAsync(page);

        var preview = Row(page, Bulbs).Locator(".preview");
        await Expect(preview).ToBeVisibleAsync();
        await Expect(preview).ToHaveTextAsync(
            new System.Text.RegularExpressions.Regex(
                "^Low beam is the smaller one\\. Replace both sides"));
        await Expect(Row(page, Ferns).Locator(".preview"))
            .ToHaveCountAsync(0);

        // Below the title, one line, cut short with an ellipsis.
        var shape = await preview.EvaluateAsync<double[]>(
            """
            e => {
              const style = getComputedStyle(e);
              const title = e.parentElement.querySelector(':scope > a');
              return [
                e.getBoundingClientRect().height,
                parseFloat(style.fontSize),
                e.scrollWidth - e.clientWidth,
                e.getBoundingClientRect().top
                  - title.getBoundingClientRect().bottom,
              ];
            }
            """);
        Assert.True(
            shape[0] < shape[1] * 2,
            $"the preview is {shape[0]}px high at {shape[1]}px");
        Assert.True(shape[2] > 0, "the long notes are not cut short");
        Assert.True(shape[3] >= -1, "the preview is not below the title");
        Assert.Equal(
            "ellipsis",
            await preview.EvaluateAsync<string>(
                "e => getComputedStyle(e).textOverflow"));

        if (phone)
        {
            var problems = await page.EvaluateAsync<string[]>(
                PhoneLayoutTests.Problems);
            Assert.True(problems.Length == 0, string.Join("; ", problems));
        }
    }
}
