using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Nudge.Core;
using Nudge.Web.Components;
using Nudge.Web.Data;
using Nudge.Web.Tests;
using static Microsoft.Playwright.Assertions;

namespace Nudge.Web.UiTests;

/// <summary>
/// A priority has the phone app's colour wherever the web shows it,
/// on invented data, in the light and the dark scheme: on a row's
/// round mark, beside its name in the review and on the item's page,
/// and beside the editor's field as soon as it is changed.
/// </summary>
public sealed class PriorityColorTests
{
    private const string High = "rgb(209, 69, 59)";
    private const string Medium = "rgb(235, 137, 9)";
    private const string Low = "rgb(36, 111, 224)";

    private static readonly (string Title, Priority Priority)[] Rows =
    [
        ("Mend the garden gate", Priority.High),
        ("Sort the seed packets", Priority.Medium),
        ("Oil the shed hinges", Priority.Low),
        ("Sweep the porch", Priority.None),
    ];

    private static async Task<Guid> SeedAsync(BrowserHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Invented data for the priority colour test";
        var today = QuickDates.Today(
            DateTimeOffset.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById(NudgeWebFactory.TimeZone));
        foreach (var (title, priority) in Rows)
        {
            db.Items.Add(new Item(title)
            {
                State = ItemState.NextAction,
                Priority = priority,
            });
        }

        var later = new Item("Order the bean poles")
        {
            State = ItemState.NextAction,
            Priority = Priority.High,
            DeferUntil = today.AddDays(2),
        };
        later.SetDue(today.AddDays(3));
        db.Items.Add(later);
        var waiting = new Item("Hear back about the fence")
        {
            State = ItemState.WaitingFor,
            Priority = Priority.Medium,
        };
        db.Items.Add(waiting);
        await db.SaveChangesAsync();
        return waiting.Id;
    }

    private static ILocator Row(
        IPage page,
        string title)
    {
        return page.Locator(
            "li.item",
            new PageLocatorOptions { HasText = title }).First;
    }

    private static Task<string> BorderAsync(
        ILocator mark,
        string pseudo = "")
    {
        return mark.EvaluateAsync<string>(
            "(e, p) => getComputedStyle(e, p || null).borderTopColor",
            pseudo);
    }

    [PlaywrightTheory]
    [InlineData(ColorScheme.Light, "rgb(119, 128, 146)")]
    [InlineData(ColorScheme.Dark, "rgb(125, 136, 153)")]
    public async Task Priority_HasThePhonesColor(
        ColorScheme scheme,
        string none)
    {
        await using var host = await BrowserHost.StartAsync();
        var waiting = await SeedAsync(host);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                BaseURL = host.BaseAddress,
                IgnoreHTTPSErrors = true,
                ColorScheme = scheme,
            });
        var page = await context.NewPageAsync();

        await page.GotoAsync("/next");
        await BrowserHost.WaitUntilLiveAsync(page);
        string[] expected = [High, Medium, Low, none];
        for (var i = 0; i < Rows.Length; i++)
        {
            var row = Row(page, Rows[i].Title);
            Assert.Equal(
                expected[i],
                await BorderAsync(row.Locator("button.check"), "::before"));
            await Expect(row.Locator(".ring:visible")).ToHaveCountAsync(0);
        }

        // Deferred: the dashed mark in place of the button.
        await page.GotoAsync("/");
        await BrowserHost.WaitUntilLiveAsync(page);
        Assert.Equal(
            High,
            await BorderAsync(
                Row(page, "Order the bean poles").Locator(".not-yet"),
                "::before"));

        // A list that posts its forms, and the review's rows, which
        // have no button.
        await page.GotoAsync("/waiting");
        Assert.Equal(
            Medium,
            await BorderAsync(
                Row(page, "Hear back").Locator("button.check"),
                "::before"));
        await page.GotoAsync("/review");
        var reviewed = Row(page, "Hear back").Locator(".ring");
        await Expect(reviewed).ToBeVisibleAsync();
        Assert.Equal(Medium, await BorderAsync(reviewed));

        // The item's page, and its field before and after a change.
        await page.GotoAsync($"/items/{waiting}");
        await BrowserHost.WaitUntilLiveAsync(page);
        Assert.Equal(
            Medium,
            await BorderAsync(page.Locator(".fact.priority .ring")));
        var field = page.Locator("[data-section=priority]");
        Assert.Equal(Medium, await BorderAsync(field.Locator(".ring")));
        await field.Locator("select").SelectOptionAsync("Low");
        await Expect(field.Locator(".ring"))
            .ToHaveCSSAsync("border-top-color", Low);
        await field.Locator("select").SelectOptionAsync("None");
        await Expect(field.Locator(".ring")).ToHaveCountAsync(0);
    }
}
