namespace Nudge.Web.Tests.Ui;

/// <summary>
/// A project's page, as first sent: its rows by list, updating in
/// place (the browser tests in ProjectPageTests drive them), without
/// the project's name on every row, and its own capture in place of
/// the header's quick-add. Invented data.
/// </summary>
public sealed class ProjectPageTests : IAsyncLifetime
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

    private async Task<Guid> ProjectWithAnItemAsync()
    {
        var project = await _host.CreateAsync("/api/projects", "Kitchen");
        await _host.CreateItemAsync(
            $$"""{"title":"Buy paint","list":"nextAction","projectId":"{{project}}"}""");
        return project;
    }

    [Fact]
    public async Task Rows_DoNotNameTheProject_OtherViewsDo()
    {
        var project = await ProjectWithAnItemAsync();

        var page = await UiPage.OpenAsync(_host, $"/projects/{project}");
        var next = await UiPage.OpenAsync(_host, "/next");

        Assert.Equal(["Buy paint"], page.Texts("li.item > a"));
        Assert.DoesNotContain("Kitchen", page.Texts("li.item .fact"));
        Assert.Contains("Kitchen", next.Texts("li.item .fact"));
    }

    [Fact]
    public async Task HasItsOwnCapture_NotTheHeadersQuickAdd()
    {
        var project = await ProjectWithAnItemAsync();

        var page = await UiPage.OpenAsync(_host, $"/projects/{project}");

        Assert.Equal(
            ["Add to project"],
            page.Texts("main form.capture button[type=submit]"));
        Assert.Single(
            page.Document.QuerySelectorAll(
                "main form.capture input:not([type=hidden])"));
        Assert.False(page.HasForm("quick-capture"));
        Assert.Empty(page.Document.QuerySelectorAll("[autofocus]"));
    }

    // It opens a circuit, and the navigation joins it.
    [Fact]
    public async Task UpdatesInPlace()
    {
        var project = await ProjectWithAnItemAsync();

        var page = await UiPage.OpenAsync(_host, $"/projects/{project}");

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
    public async Task NoNextAction_IsWarned()
    {
        var project = await _host.CreateAsync("/api/projects", "Kitchen");
        await _host.CreateItemAsync(
            $$"""{"title":"Hear from the builder","list":"waitingFor","projectId":"{{project}}"}""");

        var page = await UiPage.OpenAsync(_host, $"/projects/{project}");

        Assert.Equal(["Waiting for"], page.Texts("section.group > h2"));
        Assert.Equal(
            ["This project has no next action."],
            page.Texts("p.warn"));
    }
}
