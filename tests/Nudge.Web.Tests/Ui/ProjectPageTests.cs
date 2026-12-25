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

    // Home > Fix the shed > Patch the roof, and Garden beside Home.
    private async Task<(Guid Home, Guid Shed, Guid Roof, Guid Garden)>
        TreeAsync()
    {
        var home = await ProjectAsync("Home", null);
        var shed = await ProjectAsync("Fix the shed", home);
        var roof = await ProjectAsync("Patch the roof", shed);
        var garden = await ProjectAsync("Garden", null);
        return (home, shed, roof, garden);
    }

    // As Todoist's project page: a "Project options" menu by the
    // name, with Edit and Delete.
    [Fact]
    public async Task Head_HasTheNameParentAndAnOptionsMenu()
    {
        var (home, shed, roof, _) = await TreeAsync();

        var page = await UiPage.OpenAsync(_host, $"/projects/{shed}");

        Assert.Equal(["Fix the shed"], page.Texts("main h1"));
        Assert.Equal(
            ["Project options"],
            page.Document.QuerySelectorAll("main button[data-menu]")
                .Select(b => b.GetAttribute("aria-label")!)
                .ToList());
        Assert.Equal(["Edit", "Delete"], page.Texts("#project-options button"));
        Assert.Equal(
            [$"/projects/{home}"],
            page.Document.QuerySelectorAll("main > p > a")
                .Select(a => a.GetAttribute("href")!)
                .ToList());
        Assert.Equal(["Patch the roof"], page.Texts("main ul.projects a"));
        Assert.Contains($"/projects/{roof}", page.Html, StringComparison.Ordinal);
    }

    // The core refuses a project under itself or under a project in
    // it, so the Edit dialog does not offer them.
    [Fact]
    public async Task EditDialog_OffersEveryParentButItselfAndWhatIsUnderIt()
    {
        var (home, shed, _, garden) = await TreeAsync();

        var page = await UiPage.OpenAsync(_host, $"/projects/{shed}");

        var select = page.Document.QuerySelector("dialog.project-dialog select")!;
        Assert.Equal(
            ["", garden.ToString(), home.ToString()],
            select.QuerySelectorAll("option")
                .Select(o => o.GetAttribute("value")!)
                .ToList());
        Assert.Equal(
            ["No parent", "Garden", "Home"],
            page.Texts("dialog.project-dialog option"));
        Assert.Equal(
            ["Edit", "Delete project?"],
            page.Texts("dialog.project-dialog h2"));
    }

    // As Todoist's: the confirmation names the projects that go too.
    // Unlike Todoist's, it says the deletion can be undone.
    [Fact]
    public async Task DeleteDialog_NamesTheProjectsUnderIt_AndOffersUndo()
    {
        var (home, _, _, _) = await TreeAsync();

        var page = await UiPage.OpenAsync(_host, $"/projects/{home}");

        Assert.Equal(
            ["Fix the shed", "Patch the roof"],
            page.Texts("dialog.project-dialog ul.doomed li"));
        Assert.Contains(
            "You can undo this afterwards.",
            page.Texts("dialog.project-dialog p"));
        Assert.Contains(
            "Home",
            page.Texts("dialog.project-dialog strong"));
    }

    // Ten things to buy are not ten next actions: they are on the
    // checklist's own page and nowhere they would be counted.
    [Fact]
    public async Task Checklist_StaysOutOfNextAndTheCounts()
    {
        var project = await _host.CreateAsync("/api/projects", "Groceries");
        await _host.ApiAsync(
            "PATCH",
            $"/api/projects/{project}",
            """{"checklist":true}""");
        foreach (var (title, list) in new[]
        {
            ("Milk", "nextAction"),
            ("Eggs", "nextAction"),
            ("Something for Sunday", "inbox"),
        })
        {
            await _host.CreateItemAsync(
                $$"""{"title":"{{title}}","list":"{{list}}","projectId":"{{project}}"}""");
        }

        await _host.CreateItemAsync(
            """{"title":"Go shopping","list":"nextAction"}""");

        var own = await UiPage.OpenAsync(_host, $"/projects/{project}");
        var next = await UiPage.OpenAsync(_host, "/next");
        var projects = await UiPage.OpenAsync(_host, "/projects");
        var review = await UiPage.OpenAsync(_host, "/review");

        Assert.Equal(
            ["Something for Sunday", "Eggs", "Milk"],
            own.Texts("li.item > a"));
        Assert.Equal(["Inbox", "Checklist"], own.Texts("section.group > h2"));
        Assert.Equal(["Go shopping"], next.Texts("li.item > a"));
        Assert.Empty(next.Texts("nav.views .count"));
        Assert.Equal(["checklist"], projects.Texts("ul.projects .fact"));
        Assert.Empty(review.Texts("ul.projects a"));
    }

    // Bought out, a checklist is just empty: it needs no next action.
    [Fact]
    public async Task Checklist_WithoutANextAction_IsNotWarned()
    {
        var project = await _host.CreateAsync("/api/projects", "Groceries");
        await _host.ApiAsync(
            "PATCH",
            $"/api/projects/{project}",
            """{"checklist":true}""");
        await _host.CreateItemAsync(
            $$"""{"title":"Saffron","list":"someday","projectId":"{{project}}"}""");

        var page = await UiPage.OpenAsync(_host, $"/projects/{project}");

        Assert.Empty(page.Texts("p.warn"));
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
