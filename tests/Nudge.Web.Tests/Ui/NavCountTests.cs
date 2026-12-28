namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The navigation's counts beside Today, Inbox and Notifications, on
/// invented data, as a page is first sent; and on which pages the
/// navigation joins the page's circuit to keep them current. The
/// clock is at 23:30 on Friday 13 November 2026 in New York, the
/// owner's zone: "today" is the 13th.
/// </summary>
public sealed class NavCountTests : IAsyncLifetime
{
    /// <summary>04:30 UTC on the 14th: 23:30 on the 13th in New York.
    /// </summary>
    private static readonly DateTimeOffset Now =
        new(2026, 11, 14, 4, 30, 0, TimeSpan.Zero);

    private readonly WebUiHost _host = new(now: Now);

    public async Task InitializeAsync()
    {
        await _host.SignInAsync();
    }

    public Task DisposeAsync()
    {
        _host.Dispose();
        return Task.CompletedTask;
    }

    private Task<Guid> ItemAsync(
        string title,
        string extra = "")
    {
        return _host.CreateItemAsync(
            "{\"title\":\"" + title + "\"" + extra + "}");
    }

    /// <summary>Each navigation link's first word, and its count, or
    /// "" when it has none.</summary>
    private static Dictionary<string, string> Counts(UiPage page)
    {
        return page.Document.QuerySelectorAll("nav.views a")
            .ToDictionary(
                a => a.TextContent.Trim().Split()[0],
                a => a.QuerySelector(".count")?.TextContent.Trim() ?? "");
    }

    private static string? NotificationsClass(UiPage page)
    {
        return page.Document
            .QuerySelector("nav.views a[href='/notifications']")!
            .GetAttribute("class");
    }

    [Fact]
    public async Task Counts_Inbox_Today_AndNotifications()
    {
        await ItemAsync("Captured once");
        await ItemAsync("Captured twice");
        var done = await ItemAsync("Captured and done");
        await _host.ApiAsync("POST", $"/api/items/{done}/complete");
        // Due today, and its 09:00 reminder in New York has passed.
        await ItemAsync(
            "Fired this morning",
            ""","list":"nextAction","due":{"date":"2026-11-13"},"reminders":[{"offsetMinutes":540}]""");
        // Due tomorrow at midnight: neither today nor come due.
        await ItemAsync(
            "Fires at midnight",
            ""","list":"nextAction","due":{"date":"2026-11-14"},"reminders":[{"offsetMinutes":0}]""");

        var page = await UiPage.OpenAsync(_host, "/projects");

        var counts = Counts(page);
        Assert.Equal("1", counts["Today"]);
        Assert.Equal("2", counts["Inbox"]);
        Assert.Equal("1", counts["Notifications"]);
        Assert.Equal("", counts["Next"]);
        Assert.Contains("alert", NotificationsClass(page) ?? "");
        // More, which holds Notifications on a phone, stands out with it.
        var more = page.Document.QuerySelector("nav.views button.more")!;
        Assert.Contains("alert", more.GetAttribute("class") ?? "");
        Assert.Equal("1", more.QuerySelector(".count")!.TextContent.Trim());
        Assert.Equal(
            ["Fired this morning"],
            (await UiPage.OpenAsync(_host, "/notifications")).Texts("li.item > a"));
    }

    [Fact]
    public async Task NoCounts_AndNotificationsPlain_WhenNothingIsThere()
    {
        await ItemAsync(
            "Someday, no date",
            ""","list":"someday" """);

        var page = await UiPage.OpenAsync(_host, "/projects");

        Assert.Empty(page.Texts("nav.views .count"));
        Assert.DoesNotContain("alert", NotificationsClass(page) ?? "");
        Assert.DoesNotContain(
            "alert",
            page.Document.QuerySelector("nav.views button.more")!
                .GetAttribute("class") ?? "");
    }

    // A page that shows changes made elsewhere opens a circuit anyway, and
    // the navigation joins it (its Blazor marker is in the header);
    // every other page stays static, with no circuit for the counts.
    [Theory]
    [InlineData("/", true)]
    [InlineData("/inbox", true)]
    [InlineData("/next", true)]
    [InlineData("/today", true)]
    [InlineData("/item", true)]
    [InlineData("/phones", false)]
    [InlineData("/keys", false)]
    [InlineData("/deliveries", false)]
    [InlineData("/projects", true)]
    [InlineData("/waiting", true)]
    [InlineData("/someday", true)]
    [InlineData("/review", true)]
    [InlineData("/notifications", true)]
    [InlineData("/changes", true)]
    public async Task Nav_JoinsTheCircuit_OnlyWhereThePageUpdatesInPlace(
        string path,
        bool live)
    {
        if (path == "/item")
        {
            path = $"/items/{await ItemAsync("Looked at")}";
        }

        var page = await UiPage.OpenAsync(_host, path);

        var header = page.Document.QuerySelector("header.top")!.InnerHtml;
        Assert.Equal(
            live,
            header.Contains("Blazor:", StringComparison.Ordinal));
        Assert.Single(page.Document.QuerySelectorAll("nav.views"));
    }

    // The not-found page shows at a missing item's address; it opens
    // no circuit, so neither does the navigation.
    [Fact]
    public async Task Nav_StaysStatic_WhereAnItemIsMissing()
    {
        var reply = await _host.GetAsync($"/items/{Guid.NewGuid()}");
        var html = await reply.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.NotFound, reply.StatusCode);
        var document = new AngleSharp.Html.Parser.HtmlParser()
            .ParseDocument(html);
        Assert.Single(document.QuerySelectorAll("nav.views"));
        Assert.DoesNotContain(
            "Blazor:",
            document.QuerySelector("header.top")!.InnerHtml,
            StringComparison.Ordinal);
    }

    // The site root shows Today, as Todoist opens on Today.
    [Fact]
    public async Task SiteRoot_MarksToday()
    {
        var page = await UiPage.OpenAsync(_host, "/");

        Assert.Equal(
            "Today",
            page.Document.QuerySelector("h1")!.TextContent);
        Assert.Equal(
            ["Today"],
            page.Document.QuerySelectorAll("nav.views a.active")
                .Select(a => a.TextContent.Trim())
                .ToList());
    }
}
