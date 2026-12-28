namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The lighter navigation, as a page is first sent: Changes, Phones,
/// API keys, the planning agent and Sign out in the header's menu,
/// out of the row of views; on a phone the
/// row is a bottom bar of Search, Today, Inbox, Next and Projects,
/// with the rest behind More (its layout is checked in the browser tests).
/// </summary>
public sealed class NavMenuTests : IAsyncLifetime
{
    private readonly WebUiHost _host = new();

    public async Task InitializeAsync()
    {
        await _host.SignInAsync();
    }

    public Task DisposeAsync()
    {
        _host.Dispose();
        return Task.CompletedTask;
    }

    private static List<string> Names(
        UiPage page,
        string selector)
    {
        return page.Document.QuerySelectorAll(selector)
            .Select(e => e.TextContent.Trim().Split()[0])
            .ToList();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/projects")]
    [InlineData("/changes")]
    public async Task Menu_HoldsChangesAndSignOut(string path)
    {
        var page = await UiPage.OpenAsync(_host, path);

        var button = page.Document
            .QuerySelector("header .account > button.menu-button")!;
        Assert.Equal("false", button.GetAttribute("aria-expanded"));
        var menu = page.Document.GetElementById(
            button.GetAttribute("aria-controls")!)!;
        Assert.Same(button.NextElementSibling, menu);
        Assert.Equal(
            ["Changes", "Phones", "API", "Planning"],
            Names(page, "#account-menu > a"));
        Assert.Equal(
            "/changes",
            menu.QuerySelector("a")!.GetAttribute("href"));
        Assert.Equal(
            "/phones",
            menu.QuerySelectorAll("a")[1].GetAttribute("href"));
        Assert.Equal(
            "/keys",
            menu.QuerySelectorAll("a")[2].GetAttribute("href"));
        var agent = menu.QuerySelectorAll("a")[3];
        Assert.Equal("Planning agent", agent.TextContent.Trim());
        Assert.Equal(PlanningAgentLink.Default, agent.GetAttribute("href"));
        Assert.Equal("_blank", agent.GetAttribute("target"));
        Assert.Equal("noopener", agent.GetAttribute("rel"));
        Assert.Single(page.Document.QuerySelectorAll(
            "#account-menu form.sign-out button[type=submit]"));
        Assert.Empty(page.Document.QuerySelectorAll(
            "nav.views a[href='/changes']"));
    }

    [Fact]
    public async Task Menu_LeavesOutThePlanningAgent_WhenItsSettingIsEmpty()
    {
        using var host = new WebUiHost(
            new Dictionary<string, string?>
            {
                [PlanningAgentLink.Setting] = "",
            });
        await host.SignInAsync();

        var page = await UiPage.OpenAsync(host, "/");

        Assert.Equal(
            ["Changes", "Phones", "API"],
            Names(page, "#account-menu > a"));
    }

    [Fact]
    public async Task Views_SearchAndTheMainFour_ThenMoreForTheRest()
    {
        var page = await UiPage.OpenAsync(_host, "/projects");

        Assert.Equal(
            ["Search", "Today", "Inbox", "Next", "Projects"],
            Names(page, "nav.views > a"));
        var more = page.Document.QuerySelector("nav.views > button.more")!;
        Assert.Equal("false", more.GetAttribute("aria-expanded"));
        Assert.Same(
            more.NextElementSibling,
            page.Document.GetElementById(more.GetAttribute("aria-controls")!));
        Assert.Equal(
            ["Waiting", "Someday", "Review", "Notifications"],
            Names(page, "nav.views > .more-views > a"));
    }

    [Theory]
    [InlineData("/waiting", true)]
    [InlineData("/someday", true)]
    [InlineData("/review", true)]
    [InlineData("/notifications", true)]
    [InlineData("/WAITING", true)]
    [InlineData("/review/", true)]
    [InlineData("/", false)]
    [InlineData("/today", false)]
    [InlineData("/inbox", false)]
    [InlineData("/next", false)]
    [InlineData("/projects", false)]
    [InlineData("/changes", false)]
    public async Task More_IsMarked_WhileOneOfItsViewsShows(
        string path,
        bool marked)
    {
        var page = await UiPage.OpenAsync(_host, path);

        var more = page.Document.QuerySelector("nav.views button.more")!;
        Assert.Equal(
            marked,
            more.ClassList.Contains("active"));
    }
}
