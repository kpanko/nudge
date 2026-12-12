using Microsoft.Playwright;

namespace Nudge.Web.UiTests;

/// <summary>
/// The phones a phone-size test runs on: the plain 375x812 Chromium
/// phone the tests began with, and Playwright's own descriptions of
/// an iPhone (WebKit, Safari's engine) and a Pixel (Chromium), with
/// their screen sizes, pixel ratios and user agents. Firefox has no
/// mobile mode in Playwright, so its phone is the 375x812 screen with
/// touch.
/// </summary>
internal static class Phones
{
    public const string Plain = "375x812";
    public const string IPhone = "iPhone 13";
    public const string Pixel = "Pixel 7";
    public const string Firefox = "Firefox 375x812";

    /// <summary>Each phone, for a theory's
    /// <c>MemberData</c>.</summary>
    public static TheoryData<string> All =>
        new() { Plain, IPhone, Pixel, Firefox };

    /// <summary>Starts the browser the phone needs.</summary>
    public static Task<IBrowser> LaunchAsync(
        IPlaywright playwright,
        string phone)
    {
        var engine = phone switch
        {
            IPhone => playwright.Webkit,
            Firefox => playwright.Firefox,
            _ => playwright.Chromium,
        };
        return engine.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
    }

    /// <summary>A context with the phone's screen, touch and, where
    /// the engine has one, its mobile mode, on the test's host.
    /// </summary>
    public static Task<IBrowserContext> NewContextAsync(
        IPlaywright playwright,
        IBrowser browser,
        BrowserHost host,
        string phone)
    {
        var options = phone is IPhone or Pixel
            ? new BrowserNewContextOptions(playwright.Devices[phone])
            : new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = 375, Height = 812 },
                IsMobile = phone == Plain,
                HasTouch = true,
            };
        options.BaseURL = host.BaseAddress;
        options.IgnoreHTTPSErrors = true;
        return browser.NewContextAsync(options);
    }
}
