using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Skills;
using ModelContextProtocol.Protocol;
using Nudge.Web.Auth;
using Nudge.Web.Data;
using Nudge.Web.Mcp;
using Nudge.Web.Tests.Api;

namespace Nudge.Web.Tests.Mcp;

/// <summary>
/// The MCP server, driven by the SDK's own client over HTTP, as
/// planning-agent will drive it: its tools, their text, and that its
/// writes are the API's writes. The clock is Friday 13 November 2026,
/// midday in New York. Invented data only.
/// </summary>
public sealed class McpToolTests : IAsyncLifetime
{
    private static readonly string[] ToolNames =
    [
        "add_task",
        "complete_task",
        "delete_task",
        "find_tasks",
        "find_tasks_by_date",
        "get_planning_guide",
        "get_projects",
        "get_task",
        "reschedule_tasks",
        "update_task",
    ];

    private readonly BeforeWrite _beforeWrite = new();
    private readonly Api.Api _api;
    private McpClient _client = null!;

    private string _phone = "";
    private string _errands = "";
    private string _home = "";
    private string _kitchen = "";
    private string _work = "";
    private string _milk = "";
    private string _plumber = "";
    private string _thought = "";
    private string _plants = "";

    public McpToolTests()
    {
        _api = new Api.Api(
            services: services => services.ConfigureDbContext<NudgeDbContext>(
                options => options.AddInterceptors(_beforeWrite)));
    }

    public async Task InitializeAsync()
    {
        _client = await ConnectAsync(_api.Token);
        _phone = await _api.CreateContextAsync("phone");
        _errands = await _api.CreateContextAsync("errands");
        _home = await _api.CreateProjectAsync("Home");
        _kitchen = await _api.CreateProjectAsync("Kitchen", _home);
        _work = await _api.CreateProjectAsync("Work");
        _milk = await IdAsync(
            $$"""
            {"title":"Buy milk","list":"nextAction","projectId":"{{_kitchen}}",
             "priority":"low","due":{"date":"2026-11-13"},
             "contextIds":["{{_errands}}"]}
            """);
        _plumber = await IdAsync(
            $$"""
            {"title":"Call plumber","list":"nextAction","projectId":"{{_home}}",
             "priority":"high","due":{"date":"2026-11-12","time":"09:00:00"},
             "contextIds":["{{_phone}}"],"notes":"Ask about the leak"}
            """);
        _thought = await IdAsync("""{"title":"Inbox thought"}""");
        _plants = (await _api.CreateWeeklyAsync())["id"]!.GetValue<string>();
    }

    public async Task DisposeAsync()
    {
        await _client.DisposeAsync();
        _api.Dispose();
    }

    [Fact]
    public async Task ListsExactlyItsTools()
    {
        var tools = await _client.ListToolsAsync();
        Assert.Equal(
            ToolNames,
            tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task WithoutAToken_IsRefused()
    {
        var reply = await _api.SendAsAsync(
            null,
            "POST",
            McpSetup.Path,
            """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        Assert.Equal(HttpStatusCode.Unauthorized, reply.Status);
    }

    [Fact]
    public void OnlyAnApiTokenIsRead()
    {
        var endpoints = _api.Services
            .GetRequiredService<EndpointDataSource>()
            .Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.TrimStart('/')
                .StartsWith("mcp", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(endpoints);
        foreach (var endpoint in endpoints)
        {
            var policies = endpoint.Metadata
                .GetOrderedMetadata<AuthorizationPolicy>();
            Assert.Contains(
                policies,
                policy => policy.AuthenticationSchemes.SequenceEqual(
                    [ApiTokenAuthentication.Scheme]));
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
        }
    }

    [Fact]
    public async Task GetTask_GivesTheLineNotesAndProject()
    {
        var text = await OkAsync("get_task", ("task_id", _plumber));
        Assert.Equal(
            $"[{_plumber}] Call plumber | due: 2026-11-12 09:00 | p1 [phone]"
            + "\n  Project: Home"
            + "\n  Description: Ask about the leak",
            text);
    }

    [Fact]
    public async Task GetTask_UnknownId_IsAnError()
    {
        var (text, error) = await CallAsync(
            "get_task",
            ("task_id", Guid.NewGuid().ToString()));
        Assert.True(error);
        Assert.StartsWith("Error: There is no task", text);
    }

    [Fact]
    public async Task GetProjects_InboxFirst_ThenNestedPaths()
    {
        Assert.Equal(
            "[inbox] Inbox"
            + $"\n[{_home}] Home"
            + $"\n[{_kitchen}] Home / Kitchen"
            + $"\n[{_work}] Work",
            await OkAsync("get_projects"));
    }

    [Theory]
    [InlineData("today", "milk")]
    [InlineData("overdue", "plumber")]
    [InlineData("today | overdue", "plumber,milk")]
    [InlineData("today, overdue", "plumber,milk")]
    [InlineData("p1", "plumber")]
    [InlineData("p3 & @errands", "milk")]
    [InlineData("#Home", "plumber")]
    [InlineData("##home", "plumber,milk")]
    [InlineData("#Inbox", "plants,thought")]
    [InlineData("no date", "thought")]
    [InlineData("recurring", "plants")]
    [InlineData("!recurring & !no date", "plumber,milk")]
    [InlineData("search: MILK", "milk")]
    [InlineData("due before: today", "plumber")]
    [InlineData("due after: 2026-11-13", "plants")]
    [InlineData("due: 2026-11-20 | (@phone & p1)", "plumber,plants")]
    public async Task FindTasks_ReadsTheFilterSubset(
        string query,
        string expected)
    {
        Assert.Equal(
            Names(expected),
            Ids(await OkAsync("find_tasks", ("query", query))));
    }

    [Theory]
    [InlineData("7 days", "'7 days' is not a filter")]
    [InlineData("@nowhere", "There is no context 'nowhere'")]
    [InlineData("#Garden", "There is no project 'Garden'")]
    [InlineData("today &", "The query ends where a term is needed")]
    [InlineData("(today", "A '(' is not closed")]
    public async Task FindTasks_RefusesWhatItCannotRead(
        string query,
        string reason)
    {
        var (text, error) = await CallAsync("find_tasks", ("query", query));
        Assert.True(error);
        Assert.StartsWith("Error: ", text);
        Assert.Contains(reason, text);
        Assert.Contains("Supported:", text);
    }

    [Fact]
    public async Task FindTasks_ParametersAllMatch()
    {
        Assert.Equal(
            Names("milk"),
            Ids(await OkAsync(
                "find_tasks",
                ("project_id", _kitchen),
                ("label", "Errands"))));
        Assert.Equal(
            Names("plants,thought"),
            Ids(await OkAsync("find_tasks", ("project_id", "inbox"))));
        Assert.Equal(
            "No tasks found.",
            await OkAsync(
                "find_tasks",
                ("search", "milk"),
                ("label", "phone")));
    }

    [Fact]
    public async Task FindTasks_ShowsTheListAndRepeat()
    {
        var text = await OkAsync("find_tasks", ("query", "recurring"));
        Assert.Equal(
            $"[{_plants}] Water the plants | due: 2026-11-20 14:30"
            + " (recurring) | p4 | list: inbox",
            text);
    }

    [Fact]
    public async Task FindTasksByDate_OneDayOrARange()
    {
        Assert.Equal(
            Names("milk"),
            Ids(await OkAsync(
                "find_tasks_by_date",
                ("start_date", "today"))));
        Assert.Equal(
            Names("plumber,milk,plants"),
            Ids(await OkAsync(
                "find_tasks_by_date",
                ("start_date", "2026-11-12"),
                ("end_date", "2026-11-20"))));
        var (text, error) = await CallAsync(
            "find_tasks_by_date",
            ("start_date", "next week"));
        Assert.True(error);
        Assert.Contains("is not YYYY-MM-DD", text);
    }

    [Fact]
    public async Task AddTask_WithAProject_IsANextActionThere()
    {
        var text = await OkAsync(
            "add_task",
            ("content", "Fix the tap"),
            ("description", "Washer"),
            ("project_id", _home),
            ("due_string", "2026-11-14 10:15"),
            ("priority", 3),
            ("labels", new[] { "Phone", "errands" }));
        var id = IdOf(text);
        Assert.Equal(
            $"Created: [{id}] Fix the tap | due: 2026-11-14 10:15 | p2"
            + " [errands, phone]",
            text);

        var item = await _api.GetAsync($"/api/items/{id}");
        Assert.Equal("nextAction", item["list"]!.GetValue<string>());
        Assert.Equal(_home, item["projectId"]!.GetValue<string>());
        Assert.Equal("Washer", item["notes"]!.GetValue<string>());
        Assert.Equal("medium", item["priority"]!.GetValue<string>());
    }

    [Fact]
    public async Task AddTask_WithoutAProject_GoesToTheInbox()
    {
        var text = await OkAsync(
            "add_task",
            ("content", "Think about holidays"),
            ("due_string", "every monday"));
        var id = IdOf(text);
        Assert.Equal(
            $"Created: [{id}] Think about holidays | due: 2026-11-16"
            + " (recurring) | p4 | list: inbox",
            text);
        var item = await _api.GetAsync($"/api/items/{id}");
        Assert.Equal(
            "FREQ=WEEKLY;BYDAY=MO",
            item["repeat"]!["rule"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("tomorrow", "2026-11-14", false)]
    [InlineData("friday", "2026-11-13", false)]
    // As Todoist reads it: on a Friday, the Friday after next.
    [InlineData("next friday", "2026-11-27", false)]
    [InlineData("every! 2 weeks", "2026-11-13", true)]
    [InlineData("every 15th at 9am", "2026-11-15 09:00", true)]
    public async Task AddTask_ReadsTodoistDueWords(
        string dueString,
        string due,
        bool recurring)
    {
        var text = await OkAsync(
            "add_task",
            ("content", "Something"),
            ("due_string", dueString));
        Assert.Contains(
            $"| due: {due}{(recurring ? " (recurring)" : "")} |",
            text);
    }

    [Fact]
    public async Task AddTask_RefusesUnknownWordsLabelsAndProjects()
    {
        var before = _api.Count("Items");
        var cases = new ((string Name, object Value) Argument, string Reason)[]
        {
            (("due_string", "whenever"), "is not understood"),
            (("labels", new[] { "phnoe" }), "no context (label) 'phnoe'"),
            (("project_id", Guid.NewGuid().ToString()), "no project"),
            (("priority", 5), "priority must be 1"),
        };
        foreach (var ((name, value), reason) in cases)
        {
            var (text, error) = await CallAsync(
                "add_task",
                ("content", "Nope"),
                (name, value));
            Assert.True(error, name);
            Assert.Contains(reason, text);
        }

        Assert.Equal(before, _api.Count("Items"));
    }

    [Fact]
    public async Task UpdateTask_EditsAndReplacesContexts()
    {
        var text = await OkAsync(
            "update_task",
            ("task_id", _milk),
            ("content", "Buy oat milk"),
            ("description", "Two cartons"),
            ("priority", 4),
            ("labels", new[] { "phone" }));
        Assert.Equal(
            $"Updated: [{_milk}] Buy oat milk | due: 2026-11-13 | p1 [phone]",
            text);
        var item = await _api.GetAsync($"/api/items/{_milk}");
        Assert.Equal("Two cartons", item["notes"]!.GetValue<string>());
        Assert.Equal(_kitchen, item["projectId"]!.GetValue<string>());
    }

    [Fact]
    public async Task UpdateTask_FilesAnInboxItemIntoAProject_AndBack()
    {
        await OkAsync(
            "update_task",
            ("task_id", _thought),
            ("project_id", _work));
        var item = await _api.GetAsync($"/api/items/{_thought}");
        Assert.Equal("nextAction", item["list"]!.GetValue<string>());
        Assert.Equal(_work, item["projectId"]!.GetValue<string>());

        await OkAsync(
            "update_task",
            ("task_id", _thought),
            ("project_id", "inbox"));
        item = await _api.GetAsync($"/api/items/{_thought}");
        Assert.Equal("inbox", item["list"]!.GetValue<string>());
        Assert.Null(item["projectId"]);
    }

    [Fact]
    public async Task UpdateTask_AnUnknownLabel_ChangesNothing()
    {
        var before = _api.Count("Changes");
        var (text, error) = await CallAsync(
            "update_task",
            ("task_id", _milk),
            ("content", "Renamed"),
            ("labels", new[] { "phone", "nowhere" }));
        Assert.True(error);
        Assert.Contains("'nowhere'", text);
        Assert.Equal(before, _api.Count("Changes"));
    }

    [Fact]
    public async Task CompleteTask_ARepeatMovesOn_AnItemIsDone()
    {
        Assert.Equal(
            "Completed: Water the plants",
            await OkAsync("complete_task", ("task_id", _plants)));
        var plants = await _api.GetAsync($"/api/items/{_plants}");
        Assert.Equal(
            "2026-11-27",
            plants["due"]!["date"]!.GetValue<string>());

        Assert.Equal(
            "Completed: Buy milk",
            await OkAsync("complete_task", ("task_id", _milk)));
        Assert.Equal(
            Names("plumber"),
            Ids(await OkAsync(
                "find_tasks",
                ("query", "##Home"))));
    }

    [Fact]
    public async Task DeleteTask_RemovesIt_AndCanBeUndone()
    {
        Assert.Equal(
            "Deleted: Inbox thought",
            await OkAsync("delete_task", ("task_id", _thought)));
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await _api.SendAsync("GET", $"/api/items/{_thought}")).Status);

        var change = (await _api.GetAsync("/api/changes?limit=1"))[0]!;
        await _api.WriteAsync(
            "POST",
            $"/api/changes/{change["id"]}/undo");
        await _api.GetAsync($"/api/items/{_thought}");
    }

    [Fact]
    public async Task RescheduleTasks_ReportsEachTask()
    {
        var unknown = Guid.NewGuid().ToString();
        var text = await OkAsync(
            "reschedule_tasks",
            ("tasks", new object[]
            {
                new { task_id = _milk, date = "tomorrow" },
                new { task_id = _plants, date = "2026-11-21" },
                new { task_id = _thought, date = "2026-11-16", time = "08:30" },
                new { task_id = _plumber, date = "tomorrow" },
                new { task_id = unknown, date = "today" },
            }));
        var lines = text.Split('\n');
        Assert.Equal(5, lines.Length);
        Assert.Equal("✓ 'Buy milk' -> 2026-11-14", lines[0]);
        Assert.Equal("✓ 'Water the plants' -> 2026-11-21", lines[1]);
        Assert.Equal("✓ 'Inbox thought' -> 2026-11-16 08:30", lines[2]);
        Assert.StartsWith(
            $"✗ {_plumber}: PriorityProtectedError: Refusing",
            lines[3]);
        Assert.StartsWith($"✗ {unknown}: There is no task", lines[4]);

        // The repeat keeps its rule and its time; the p1 item stays.
        var plants = await _api.GetAsync($"/api/items/{_plants}");
        Assert.Equal("2026-11-21", plants["due"]!["date"]!.GetValue<string>());
        Assert.Equal("14:30:00", plants["due"]!["time"]!.GetValue<string>());
        Assert.Equal(
            "FREQ=WEEKLY;BYDAY=FR",
            plants["repeat"]!["rule"]!.GetValue<string>());
        var plumber = await _api.GetAsync($"/api/items/{_plumber}");
        Assert.Equal("2026-11-12", plumber["due"]!["date"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(9, true)]
    public async Task RescheduleTasks_TakesAtMostEight(
        int count,
        bool refused)
    {
        var ids = new List<string>();
        for (var i = 0; i < count; i++)
        {
            ids.Add(await IdAsync(
                $$"""
                {"title":"Task {{i}}","due":{"date":"2026-11-13"} }
                """));
        }

        var (text, error) = await CallAsync(
            "reschedule_tasks",
            ("tasks", ids
                .Select(id => new { task_id = id, date = "tomorrow" })
                .ToArray()));

        Assert.Equal(refused, error);
        if (refused)
        {
            Assert.StartsWith("Error: nothing was moved. 9 tasks", text);
        }

        foreach (var id in ids)
        {
            var item = await _api.GetAsync($"/api/items/{id}");
            Assert.Equal(
                refused ? "2026-11-13" : "2026-11-14",
                item["due"]!["date"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task ServesThePlanningSkills_AsTheGuideToolDoes()
    {
        var skills = await _client.ListSkillsAsync();
        Assert.Equal(
            ["plan-my-week", "replan-today"],
            skills.Select(skill => skill.Name).Order(StringComparer.Ordinal));
        foreach (var listed in skills)
        {
            // As a chat loads it: the entry again, then the file,
            // checked against the entry's digest and size.
            var skill = await _client.GetSkillAsync(listed.Uri);
            var file = await _client.ReadSkillResourceAsync(skill, skill.Uri);
            var text = Assert.IsType<TextResourceContents>(
                Assert.Single(file.Contents)).Text;
            Assert.StartsWith($"---\nname: {skill.Name}\n", text);
            Assert.False(string.IsNullOrWhiteSpace(skill.Description));
            Assert.Equal(
                text,
                await OkAsync("get_planning_guide", ("guide", skill.Name!)));
        }
    }

    [Fact]
    public async Task GetPlanningGuide_AnUnknownGuide_IsRefused()
    {
        var (text, error) = await CallAsync(
            "get_planning_guide",
            ("guide", "../secrets"));
        Assert.True(error);
        Assert.Contains("The guides are: plan-my-week, replan-today.", text);
    }

    [Fact]
    public async Task RescheduleTasks_ToTheSameDay_ChangesNothing()
    {
        var before = _api.Count("Changes");
        Assert.Equal(
            "✓ 'Buy milk' -> 2026-11-13",
            await OkAsync(
                "reschedule_tasks",
                ("tasks", new object[]
                {
                    new { task_id = _milk, date = "2026-11-13" },
                })));
        Assert.Equal(before, _api.Count("Changes"));
    }

    [Fact]
    public async Task Writes_AreTheApisWrites_WithAKeyEach()
    {
        var keysBefore = _api.Count("IdempotencyRecords");
        await OkAsync("add_task", ("content", "Logged"));
        await OkAsync(
            "update_task",
            ("task_id", _thought),
            ("labels", new[] { "phone", "errands" }));
        await OkAsync("complete_task", ("task_id", _milk));

        var changes = (await _api.GetAsync("/api/changes?limit=4"))
            .AsArray()
            .Select(c => (
                Source: c!["source"]!.GetValue<string>(),
                Description: c["description"]!.GetValue<string>()))
            .Reverse()
            .ToList();
        Assert.Equal(
            [
                ($"api:{Api.Api.TokenName}", "Create item"),
                ($"api:{Api.Api.TokenName}", "Add context to item"),
                ($"api:{Api.Api.TokenName}", "Add context to item"),
                ($"api:{Api.Api.TokenName}", "Complete item"),
            ],
            changes);
        // The seed data was written with no keys: every record is
        // one of these writes'.
        Assert.Equal(0, keysBefore);
        var keys = _api.Rows("IdempotencyRecords");
        Assert.Equal(4, keys.Count);
        Assert.All(
            keys,
            row => Assert.StartsWith(McpWrites.KeyPrefix, row));
    }

    [Fact]
    public async Task RescheduleTasks_ABrokenEntry_DoesNotStopTheOthers()
    {
        var text = await OkAsync(
            "reschedule_tasks",
            ("tasks", new object?[]
            {
                new { task_id = _milk },
                null,
                new { task_id = _thought, date = "tomorrow", time = "25:00" },
                new { task_id = _milk, date = "tomorrow" },
            }));
        var lines = text.Split('\n');
        Assert.Equal(4, lines.Length);
        Assert.Equal($"✗ {_milk}: date is required.", lines[0]);
        Assert.StartsWith("✗ (no task_id): The entry is empty", lines[1]);
        Assert.Equal($"✗ {_thought}: time '25:00' is not HH:MM.", lines[2]);
        Assert.Equal("✓ 'Buy milk' -> 2026-11-14", lines[3]);
    }

    [Theory]
    [InlineData("!")]
    [InlineData("&")]
    [InlineData("()")]
    [InlineData("|")]
    [InlineData("today | | overdue")]
    [InlineData("search:")]
    public async Task FindTasks_OperatorsAlone_AreRefused(string query)
    {
        var (text, error) = await CallAsync("find_tasks", ("query", query));
        Assert.True(error);
        Assert.StartsWith("Error: ", text);
    }

    [Fact]
    public async Task FindTasks_AVeryLongQuery_IsRefused_NotRun()
    {
        var (text, error) = await CallAsync(
            "find_tasks",
            ("query", new string('!', 200_000) + "today"));
        Assert.True(error);
        Assert.Contains("longer than 1000 characters", text);

        // The app is still up.
        await OkAsync("get_projects");
    }

    [Fact]
    public async Task AFinishedItem_IsShownAsSuch_AndNotWritten()
    {
        await OkAsync("complete_task", ("task_id", _milk));
        Assert.EndsWith(
            "| completed",
            FirstLine(await OkAsync("get_task", ("task_id", _milk))));

        var before = _api.Count("Changes");
        foreach (var (tool, arguments) in new (string, (string, object)[])[]
                 {
                     ("complete_task", [("task_id", _milk)]),
                     ("delete_task", [("task_id", _milk)]),
                     ("update_task", [("task_id", _milk), ("content", "x")]),
                 })
        {
            var (text, error) = await CallAsync(tool, arguments);
            Assert.True(error, tool);
            Assert.Equal($"Error: The task {_milk} is completed.", text);
        }

        Assert.Equal(
            $"✗ {_milk}: The task {_milk} is completed.",
            await OkAsync(
                "reschedule_tasks",
                ("tasks", new object[]
                {
                    new { task_id = _milk, date = "tomorrow" },
                })));
        Assert.Equal(before, _api.Count("Changes"));
    }

    [Fact]
    public async Task UpdateTask_WithNothingToChange_SaysSo()
    {
        var before = _api.Count("Changes");
        Assert.Equal(
            "No changes specified.",
            await OkAsync("update_task", ("task_id", _milk)));
        Assert.Equal(before, _api.Count("Changes"));
    }

    [Fact]
    public async Task AnItemNotToBeMoved_IsMarked()
    {
        await _api.WriteAsync(
            "PATCH",
            $"/api/items/{_milk}",
            """{"doNotAutoReschedule":true}""");
        Assert.EndsWith(
            "| no auto-reschedule",
            FirstLine(await OkAsync("get_task", ("task_id", _milk))));
    }

    [Fact]
    public async Task DurationAndDeadline_AreShown_AddedAndCleared()
    {
        var added = await OkAsync(
            "add_task",
            ("content", "Paint the fence"),
            ("duration", 90),
            ("deadline_date", "2026-12-20"));
        Assert.EndsWith(
            "| p4 | list: inbox | duration: 1h 30m | deadline: 2026-12-20",
            added);

        var updated = await OkAsync(
            "update_task",
            ("task_id", _milk),
            ("duration", 2),
            ("duration_unit", "day"),
            ("deadline_date", "2026-11-30"));
        Assert.Contains("| duration: 48h | deadline: 2026-11-30", updated);
        var item = await _api.GetAsync($"/api/items/{_milk}");
        Assert.Equal(2880, item["duration"]!.GetValue<int>());

        var cleared = await OkAsync(
            "update_task",
            ("task_id", _milk),
            ("duration", 0),
            ("deadline_date", "none"));
        Assert.DoesNotContain("duration:", cleared);
        Assert.DoesNotContain("deadline:", cleared);
    }

    [Fact]
    public async Task DurationAndDeadline_OutOfRange_AreRefused()
    {
        var before = _api.Count("Changes");
        var cases = new (
            (string Name, object Value)[] Arguments,
            string Reason)[]
        {
            ([("duration", 8), ("duration_unit", "day")], "to a week"),
            ([("duration", -3)], "1 minute to a week"),
            ([("duration", 5), ("duration_unit", "hour")], "duration_unit"),
            ([("deadline_date", "soon")], "is not YYYY-MM-DD"),
        };
        foreach (var (arguments, reason) in cases)
        {
            var (text, error) = await CallAsync(
                "update_task",
                [("task_id", _milk), .. arguments]);
            Assert.True(error, reason);
            Assert.Contains(reason, text);
        }

        Assert.Equal(before, _api.Count("Changes"));
    }

    [Fact]
    public async Task AnEmptyDueString_IsNoDueDate()
    {
        Assert.Contains(
            "| due: no due date |",
            await OkAsync(
                "add_task",
                ("content", "Someday maybe"),
                ("due_string", "")));
    }

    [Theory]
    [InlineData("update_task", "Edit item")]
    [InlineData("update_task labels", "Add context to item")]
    [InlineData("delete_task", "Delete item")]
    [InlineData("reschedule_tasks", "Reschedule item")]
    public async Task AnItemCompletedJustBeforeTheWrite_IsNotWritten(
        string tool,
        string description)
    {
        _beforeWrite.Once(
            description,
            () => _api.WriteAsync("POST", $"/api/items/{_milk}/complete", "{}"));
        var before = _api.Count("Changes");

        var (text, error) = tool switch
        {
            "update_task" => await CallAsync(
                tool,
                ("task_id", _milk),
                ("content", "x")),
            "update_task labels" => await CallAsync(
                "update_task",
                ("task_id", _milk),
                ("labels", new[] { "errands", "phone" })),
            "delete_task" => await CallAsync(tool, ("task_id", _milk)),
            _ => await CallAsync(
                tool,
                ("tasks", new object[]
                {
                    new { task_id = _milk, date = "tomorrow" },
                })),
        };

        if (tool == "reschedule_tasks")
        {
            Assert.False(error, text);
            Assert.Equal($"✗ {_milk}: The task {_milk} is completed.", text);
        }
        else
        {
            Assert.True(error, text);
            Assert.Equal($"Error: The task {_milk} is completed.", text);
        }

        // The completion only.
        Assert.Equal(before + 1, _api.Count("Changes"));
    }

    [Fact]
    public async Task AnItemMadeP1JustBeforeTheMove_IsNotMoved()
    {
        _beforeWrite.Once(
            "Reschedule item",
            () => _api.WriteAsync(
                "PATCH",
                $"/api/items/{_milk}",
                """{"priority":"high"}"""));
        var before = _api.Count("Changes");

        var text = await OkAsync(
            "reschedule_tasks",
            ("tasks", new object[]
            {
                new { task_id = _milk, date = "tomorrow" },
            }));

        Assert.StartsWith(
            $"✗ {_milk}: PriorityProtectedError: Refusing to reschedule p1"
            + $" task 'Buy milk' ({_milk})",
            text);
        Assert.Equal(before + 1, _api.Count("Changes"));
    }

    [Fact]
    public async Task FindTasks_TakesTheDayAndTimeFromOneReading()
    {
        var lunch = await IdAsync(
            """
            {"title":"Lunch","list":"nextAction",
             "due":{"date":"2026-11-13","time":"12:00:00"}}
            """);

        // 23:59:59 and 00:00:01 in New York, by turns. Overdue either
        // side of midnight, Lunch is missed only if the day is read
        // before midnight and the time after it.
        _api.Clock.Now = new DateTimeOffset(2026, 11, 14, 4, 59, 59, TimeSpan.Zero);
        _api.Clock.Alternate =
            new DateTimeOffset(2026, 11, 14, 5, 0, 1, TimeSpan.Zero);
        var first = await OkAsync("find_tasks", ("query", "overdue"));
        var second = await OkAsync("find_tasks", ("query", "overdue"));

        // One more reading: whatever each search reads, the first and
        // third now start on different turns.
        _api.Clock.GetUtcNow();
        var third = await OkAsync("find_tasks", ("query", "overdue"));

        Assert.All(
            new[] { first, second, third },
            text => Assert.Contains(lunch, Ids(text)));
    }

    [Fact]
    public async Task ContextsNamedAlikeButForNonAsciiCase_AreToldApart()
    {
        await _api.CreateContextAsync("été");
        await _api.CreateContextAsync("ÉTÉ");

        var added = await OkAsync(
            "add_task",
            ("content", "Pack"),
            ("labels", new[] { "ÉTÉ" }));
        var id = IdOf(added);
        Assert.Contains(" [ÉTÉ] ", added);
        Assert.Equal([id], Ids(await OkAsync("find_tasks", ("query", "@ÉTÉ"))));
        Assert.DoesNotContain(
            id,
            await OkAsync("find_tasks", ("query", "@été")));

        foreach (var (tool, arguments) in new (string, (string, object)[])[]
                 {
                     ("find_tasks", [("query", "@Été")]),
                     ("add_task", [("content", "Pack"), ("labels", new[] { "Été" })]),
                 })
        {
            var (text, error) = await CallAsync(tool, arguments);
            Assert.True(error, tool);
            Assert.Contains(
                "The name 'Été' matches more than one context (ÉTÉ, été)."
                + " Give the exact name.",
                text);
        }
    }

    [Fact]
    public async Task FindTasks_KeepsTheSpacesInsideANameOrText()
    {
        var context = await _api.CreateContextAsync("two  words");
        var project = await _api.CreateProjectAsync("Far  away");
        var id = await IdAsync(
            $$"""
            {"title":"Mind the  gap","list":"nextAction",
             "projectId":"{{project}}","contextIds":["{{context}}"]}
            """);

        foreach (var query in new[]
                 {
                     "@two  words",
                     "#Far  away",
                     "##far  away",
                     "search: the  GAP",
                     "  @two  words  &  search:  the  gap  ",
                 })
        {
            Assert.Equal(
                [id],
                Ids(await OkAsync("find_tasks", ("query", query))));
        }

        var (text, error) = await CallAsync(
            "find_tasks",
            ("query", "@two words"));
        Assert.True(error);
        Assert.Contains("There is no context 'two words'.", text);
    }

    private async Task<McpClient> ConnectAsync(string token)
    {
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(_api.Client.BaseAddress!, McpSetup.Path),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = Api.Api.Bearer(token),
                },
            },
            _api.Client,
            ownsHttpClient: false);

        // The client's first probe gives up after 5 seconds by
        // default, which a machine busy with the whole suite can take;
        // the server then sees the request dropped (499).
        return await McpClient.CreateAsync(
            transport,
            new McpClientOptions
            {
                DiscoverProbeTimeout = Timeout.InfiniteTimeSpan,
                InitializationTimeout = TimeSpan.FromMinutes(5),
            });
    }

    private async Task<(string Text, bool Error)> CallAsync(
        string tool,
        params (string Name, object Value)[] arguments)
    {
        var result = await _client.CallToolAsync(
            tool,
            arguments.ToDictionary(a => a.Name, a => (object?)a.Value));
        var text = string.Join(
            "\n",
            result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        return (text, result.IsError == true);
    }

    private async Task<string> OkAsync(
        string tool,
        params (string Name, object Value)[] arguments)
    {
        var (text, error) = await CallAsync(tool, arguments);
        Assert.False(error, text);
        return text;
    }

    private async Task<string> IdAsync(string body)
    {
        return (await _api.CreateItemAsync(body))["id"]!.GetValue<string>();
    }

    /// <summary>The ids of the items named by short names, in
    /// order.</summary>
    private List<string> Names(string names)
    {
        return names.Split(',')
            .Select(
                name => name switch
                {
                    "milk" => _milk,
                    "plumber" => _plumber,
                    "thought" => _thought,
                    "plants" => _plants,
                    _ => throw new ArgumentException(name),
                })
            .ToList();
    }

    /// <summary>The ids at the start of each line, in order.</summary>
    private static List<string> Ids(string text)
    {
        return text.Split('\n').Select(IdOf).ToList();
    }

    private static string FirstLine(string text)
    {
        return text.Split('\n')[0];
    }

    private static string IdOf(string line)
    {
        var start = line.IndexOf('[', StringComparison.Ordinal) + 1;
        return line[start..line.IndexOf(']', StringComparison.Ordinal)];
    }
}
