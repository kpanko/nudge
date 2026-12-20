namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The projects beside every signed-in page (ProjectNav), as
/// Todoist's sidebar lists them: the tree by name, each a link, the
/// open project marked. Invented data.
/// </summary>
public sealed class ProjectNavTests : IAsyncLifetime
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

    private async Task<Guid> ProjectAsync(
        string name,
        Guid? parentId)
    {
        var (_, body) = await _host.ApiAsync(
            "POST",
            "/api/projects",
            System.Text.Json.JsonSerializer.Serialize(new { name, parentId }));
        return Guid.Parse(body!["data"]!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task ListsTheTree_ByName_UnderEachParent()
    {
        var home = await ProjectAsync("Home", null);
        var shed = await ProjectAsync("Fix the shed", home);
        await ProjectAsync("Patch the roof", shed);
        await ProjectAsync("garden", null);

        var page = await UiPage.OpenAsync(_host, "/today");

        Assert.Equal(
            ["Projects", "garden", "Home", "Fix the shed", "Patch the roof"],
            page.Texts("nav.project-nav a"));
        Assert.Equal(
            "/projects",
            page.Document.QuerySelector("nav.project-nav a")!
                .GetAttribute("href"));
        var roof = page.Document
            .QuerySelectorAll("nav.project-nav li")[3];
        Assert.Contains("padding-left: 2rem", roof.GetAttribute("style"));
    }

    [Fact]
    public async Task MarksTheOpenProject()
    {
        var home = await ProjectAsync("Home", null);
        await ProjectAsync("Garden", null);

        var page = await UiPage.OpenAsync(_host, $"/projects/{home}");

        Assert.Equal(
            ["Home"],
            page.Texts("nav.project-nav a[aria-current=page]"));
    }

    [Fact]
    public async Task SaysSo_WithNoProjects()
    {
        var page = await UiPage.OpenAsync(_host, "/inbox");

        Assert.Equal(["No projects yet."], page.Texts("nav.project-nav .project-nav-none"));
    }
}
