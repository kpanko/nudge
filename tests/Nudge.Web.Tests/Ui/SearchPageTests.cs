namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The search page as first sent (a plain GET form searches with no
/// circuit): what <c>?q=</c> finds, open items only, matching projects
/// above the items, the empty and no-match states, and a title that
/// looks like markup shown as typed. The typing is driven in the
/// browser tests (SearchTests). Invented data.
/// </summary>
public sealed class SearchPageTests : IAsyncLifetime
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

    private Task<Guid> ItemAsync(object item)
    {
        return _host.CreateItemAsync(
            System.Text.Json.JsonSerializer.Serialize(item));
    }

    private Task<UiPage> SearchAsync(string query)
    {
        return UiPage.OpenAsync(
            _host,
            $"/search?q={Uri.EscapeDataString(query)}");
    }

    [Fact]
    public async Task Query_ShowsOpenItemsWithEveryWord_TitleMatchesFirst()
    {
        await ItemAsync(new { title = "Paint the door", list = "nextAction" });
        await ItemAsync(new { title = "Paint the fence" });
        await ItemAsync(new { title = "Sand it", notes = "Then paint the door." });
        var done = await ItemAsync(new { title = "Paint the old door" });
        var (status, _) = await _host.ApiAsync(
            "POST",
            $"/api/items/{done}/complete");
        Assert.True((int)status < 300, status.ToString());
        var gone = await ItemAsync(new { title = "Paint the gone door" });
        (status, _) = await _host.ApiAsync("DELETE", $"/api/items/{gone}");
        Assert.True((int)status < 300, status.ToString());

        var page = await SearchAsync("door paint");

        Assert.Equal(["Search"], page.Texts("main h1"));
        Assert.Equal(["Items"], page.Texts("main section.group > h2"));
        Assert.Equal(
            ["Paint the door", "Sand it"],
            page.Texts("main li.item > a"));
        Assert.Equal(
            ["Paint", "door"],
            page.Texts("main li.item > a b"));
        Assert.Empty(page.Texts("p.empty"));
        Assert.Empty(page.Texts("main .hint"));
    }

    [Fact]
    public async Task Box_IsAGetFormHoldingTheQuery_Focused()
    {
        var page = await SearchAsync("paint door");

        var form = page.Document.QuerySelector("main form[role=search]")!;
        Assert.Equal("get", form.GetAttribute("method"));
        var box = form.QuerySelector("input[name=q]")!;
        Assert.Equal("search", box.GetAttribute("type"));
        Assert.Equal("paint door", box.GetAttribute("value"));
        Assert.True(box.HasAttribute("autofocus"));
        Assert.False(box.HasAttribute("disabled"));
    }

    // The page opens a circuit, and the navigation joins it.
    [Fact]
    public async Task UpdatesInPlace()
    {
        var page = await UiPage.OpenAsync(_host, "/search");

        Assert.Contains(
            "Blazor:",
            page.Document.QuerySelector("main")!.InnerHtml,
            StringComparison.Ordinal);
        Assert.Contains(
            "Blazor:",
            page.Document.QuerySelector("header.top")!.InnerHtml,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rows_NameTheirProject()
    {
        var kitchen = await _host.CreateAsync("/api/projects", "Kitchen");
        await ItemAsync(
            new { title = "Buy paint", list = "nextAction", projectId = kitchen });

        var page = await SearchAsync("paint");

        Assert.Contains("Kitchen", page.Texts("main li.item .fact"));
    }

    [Fact]
    public async Task MatchingProjects_AreListedAboveTheItems()
    {
        var kitchen = await _host.CreateAsync(
            "/api/projects",
            "Repaint the kitchen");
        await _host.CreateAsync("/api/projects", "Garden");
        await ItemAsync(new { title = "Buy paint" });

        var page = await SearchAsync("paint");

        Assert.Equal(
            ["Projects", "Items"],
            page.Texts("main section.group > h2"));
        var links = page.Document
            .QuerySelectorAll("main section.group ul.projects a");
        Assert.Equal(
            ["Repaint the kitchen"],
            links.Select(a => a.TextContent.Trim()).ToList());
        Assert.Equal(
            $"/projects/{kitchen}",
            links[0].GetAttribute("href"));
    }

    [Fact]
    public async Task NoQuery_ShowsOnlyTheBox()
    {
        await ItemAsync(new { title = "Buy paint" });

        var page = await UiPage.OpenAsync(_host, "/search");

        Assert.Single(page.Document.QuerySelectorAll("main input[name=q]"));
        Assert.Empty(page.Document.QuerySelectorAll("main section.group"));
        Assert.Empty(page.Texts("main li.item"));
        Assert.Empty(page.Texts("p.empty"));
    }

    [Fact]
    public async Task NoMatch_SaysSo_WithTheQuery()
    {
        await ItemAsync(new { title = "Buy paint" });

        var page = await SearchAsync("varnish");

        Assert.Equal(["No items match 'varnish'."], page.Texts("p.empty"));
        Assert.Empty(page.Document.QuerySelectorAll("main section.group"));
    }

    // Only the search's own bold is markup: a title, and the query
    // shown back, are text.
    [Fact]
    public async Task MarkupInATitle_IsShownAsTyped()
    {
        await ItemAsync(new { title = "Read <b>bold</b> & <i>tags</i>" });

        var page = await SearchAsync("tags");
        var none = await SearchAsync("<script>x</script>");

        Assert.Equal(
            ["Read <b>bold</b> & <i>tags</i>"],
            page.Texts("main li.item > a"));
        Assert.Equal(["tags"], page.Texts("main li.item > a b"));
        Assert.Empty(page.Document.QuerySelectorAll("main li.item > a i"));
        Assert.Contains(
            "&lt;b&gt;bold&lt;/b&gt;",
            page.Html,
            StringComparison.Ordinal);
        Assert.Equal(
            ["No items match '<script>x</script>'."],
            none.Texts("p.empty"));
        Assert.Empty(none.Document.QuerySelectorAll("main script"));
    }
}
