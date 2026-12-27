using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Nudge.Core;
using Nudge.Web.Api;
using Nudge.Web.Data;

namespace Nudge.Web.Mcp;

/// <summary>One entry of <c>reschedule_tasks</c>.</summary>
public sealed record RescheduleEntry(
    [property: JsonPropertyName("task_id")]
    [property: Description("The item's id.")]
    string TaskId,
    [property: JsonPropertyName("date")]
    [property: Description("YYYY-MM-DD, \"today\" or \"tomorrow\".")]
    string Date,
    [property: JsonPropertyName("time")]
    [property: Description(
        "Optional HH:MM, e.g. \"09:30\". Without it the item keeps"
        + " its time.")]
    string? Time = null);

/// <summary>
/// The tools planning-agent calls, with its Todoist tools' names,
/// parameters and text, over Nudge's items. Parameters are written as
/// the tools name them. Reads use a database context of their own;
/// writes go through <see cref="McpWrites"/>. A refusal is an error
/// result whose text starts <c>Error:</c>.
/// </summary>
[McpServerToolType]
public sealed class NudgeTools(
    IServiceScopeFactory scopes,
    McpWrites writes,
    TimeProvider clock,
    OwnerTimeZone zone,
    ILogger<NudgeTools> logger)
{
    private const string NoTasks = "No tasks found.";

    /// <summary>The most tasks one <c>reschedule_tasks</c> call may
    /// move, so that each approval covers a group the owner can
    /// judge. planning-agent has the same limit.</summary>
    public const int MaxRescheduled = 8;

    private const string InternalError =
        "internal error; the server's log has the details.";

    [McpServerTool(Name = "get_task", ReadOnly = true)]
    [Description(
        "Get one task (item) by id, with its notes and project.")]
    public Task<CallToolResult> GetTask(
        [Description("The item's id.")] string task_id)
    {
        return Run(async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = Db(scope);
            var item = await ItemAsync(db, task_id);
            var lines = new List<string> { TaskText.Line(item, Today()) };
            if (item.Project is { } project)
            {
                lines.Add($"  Project: {TaskText.ProjectPath(project)}");
            }

            if (item.Notes.Length > 0)
            {
                lines.Add($"  Description: {item.Notes}");
            }

            return string.Join("\n", lines);
        });
    }

    [McpServerTool(Name = "find_tasks", ReadOnly = true)]
    [Description(
        "Find open tasks. Every parameter given must match. query"
        + " takes part of Todoist's filter syntax: "
        + TodoistFilter.Supported)]
    public Task<CallToolResult> FindTasks(
        [Description("Todoist filter syntax, e.g. \"today | overdue\".")]
        string? query = null,
        [Description("Case-insensitive text to find in the title.")]
        string? search = null,
        [Description("A project id from get_projects, or \"inbox\".")]
        string? project_id = null,
        [Description("A context (label) name.")]
        string? label = null)
    {
        return Run(async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = Db(scope);
            var contexts = await db.Contexts.ToListAsync();
            var projects = await db.Projects.ToListAsync();
            var items = await OpenItemsAsync(db);

            if (query is { Length: > 0 })
            {
                // One reading, so that the day and the time agree
                // across midnight.
                var now = OwnerNow();
                Func<Item, bool> test;
                try
                {
                    test = TodoistFilter.Parse(
                        query,
                        new FilterScope(
                            DateOnly.FromDateTime(now),
                            TimeOnly.FromDateTime(now),
                            contexts,
                            projects));
                }
                catch (FilterRefused refused)
                {
                    throw Error(refused.Message);
                }

                items = items.Where(test).ToList();
            }

            if (search is { Length: > 0 })
            {
                items = items
                    .Where(
                        item => item.Title.Contains(
                            search,
                            StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            if (project_id is { Length: > 0 })
            {
                if (IsInbox(project_id))
                {
                    items = items
                        .Where(item => item.State == ItemState.Inbox)
                        .ToList();
                }
                else
                {
                    var project = Project(projects, project_id);
                    items = items
                        .Where(item => item.Project?.Id == project.Id)
                        .ToList();
                }
            }

            if (label is { Length: > 0 })
            {
                var context = Context(contexts, label);
                items = items
                    .Where(item => item.Contexts.Any(c => c.Id == context.Id))
                    .ToList();
            }

            return Lines(items);
        });
    }

    [McpServerTool(Name = "find_tasks_by_date", ReadOnly = true)]
    [Description(
        "Open tasks due on a date, or between two dates, both"
        + " included.")]
    public Task<CallToolResult> FindTasksByDate(
        [Description("YYYY-MM-DD, \"today\" or \"tomorrow\".")]
        string start_date,
        [Description(
            "YYYY-MM-DD (optional). If omitted, tasks due on start_date"
            + " only.")]
        string? end_date = null)
    {
        return Run(async () =>
        {
            var start = Date(start_date, "start_date");
            var end = end_date is { Length: > 0 }
                ? Date(end_date, "end_date")
                : start;
            await using var scope = scopes.CreateAsyncScope();
            var items = (await OpenItemsAsync(Db(scope)))
                .Where(item => item.DueDate >= start && item.DueDate <= end)
                .ToList();
            return Lines(items);
        });
    }

    [McpServerTool(Name = "get_projects", ReadOnly = true)]
    [Description(
        "The projects, with their ids, nested ones as \"Parent /"
        + " Child\". The inbox comes first, as the project id"
        + " \"inbox\".")]
    public Task<CallToolResult> GetProjects()
    {
        return Run(async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var projects = await Db(scope).Projects.ToListAsync();
            var lines = projects
                .Select(p => (p.Id, Path: TaskText.ProjectPath(p)))
                .OrderBy(p => p.Path, StringComparer.OrdinalIgnoreCase)
                .Select(p => $"[{p.Id}] {p.Path}")
                .Prepend($"[{TaskText.InboxId}] Inbox");
            return string.Join("\n", lines);
        });
    }

    [McpServerTool(Name = "add_task")]
    [Description(
        "Add a task. With a project it goes on Next actions in that"
        + " project; without one, in the inbox.")]
    public Task<CallToolResult> AddTask(
        [Description("Task title.")] string content,
        [Description("Notes.")] string? description = null,
        [Description("A project id from get_projects, or \"inbox\".")]
        string? project_id = null,
        [Description(
            "When it is due, in Todoist's words: \"2026-12-10\","
            + " \"2026-12-10 09:30\", \"tomorrow\", \"friday\","
            + " \"every monday\", \"every! 2 weeks\".")]
        string? due_string = null,
        [Description("1=lowest (p4), 2=p3, 3=p2, 4=highest (p1).")]
        int? priority = null,
        [Description("Context (label) names; each must exist.")]
        List<string>? labels = null,
        [Description(DurationHelp)] int? duration = null,
        [Description(DurationUnitHelp)] string? duration_unit = null,
        [Description(DeadlineHelp)] string? deadline_date = null)
    {
        return Run(async () =>
        {
            var minutes = Minutes(duration, duration_unit);
            var deadline = Deadline(deadline_date);
            Guid? projectId = null;
            List<Guid> contextIds = [];
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = Db(scope);
                if (project_id is { Length: > 0 } && !IsInbox(project_id))
                {
                    projectId = Project(
                        await db.Projects.ToListAsync(),
                        project_id).Id;
                }

                if (labels is { Count: > 0 })
                {
                    var contexts = await db.Contexts.ToListAsync();
                    contextIds = labels
                        .Select(name => Context(contexts, name).Id)
                        .Distinct()
                        .ToList();
                }
            }

            DueWanted? due = null;
            if (!string.IsNullOrWhiteSpace(due_string))
            {
                var (read, refusal) = DueString.Read(due_string, Today());
                due = read ?? throw Error(refusal!);
            }

            var body = new ItemCreate
            {
                Title = content,
                Notes = description,
                List = projectId is null
                    ? ItemState.Inbox
                    : ItemState.NextAction,
                Priority = priority is { } p ? Priority(p) : null,
                ProjectId = projectId,
                ContextIds = contextIds,
                Due = due?.Due,
                Repeat = due?.Repeat,
                Duration = minutes.Value,
                Deadline = deadline.Value,
            };
            var named = new List<string> { "title", "list", "contextIds" };
            AddIf(named, minutes.Given, "duration");
            AddIf(named, deadline.Given, "deadline");
            AddIf(named, description is not null, "notes");
            AddIf(named, priority is not null, "priority");
            AddIf(named, projectId is not null, "projectId");
            AddIf(named, due is not null, "due");
            AddIf(named, due?.Repeat is not null, "repeat");

            var created = await writes.RunAsync<ItemCreate, ItemView>(
                "POST",
                "/api/items",
                body,
                named,
                [],
                "Create item",
                ItemEndpoints.CreateAsync);
            return "Created: " + await LineAsync(created!.Id);
        });
    }

    [McpServerTool(Name = "update_task")]
    [Description(
        "Update a task's title, notes, priority, contexts (labels),"
        + " project, duration or deadline. Never use for due date"
        + " changes; use"
        + " reschedule_tasks instead.")]
    public Task<CallToolResult> UpdateTask(
        [Description("The item's id.")] string task_id,
        [Description("New title.")] string? content = null,
        [Description("New notes.")] string? description = null,
        [Description("1=lowest (p4), 2=p3, 3=p2, 4=highest (p1).")]
        int? priority = null,
        [Description(
            "The complete list of context (label) names the task"
            + " should have; each must exist.")]
        List<string>? labels = null,
        [Description(
            "Move to this project (an id from get_projects), or to the"
            + " inbox with \"inbox\".")]
        string? project_id = null,
        [Description(DurationHelp + " 0 clears it.")] int? duration = null,
        [Description(DurationUnitHelp)] string? duration_unit = null,
        [Description(DeadlineHelp + " \"none\" clears it.")]
        string? deadline_date = null)
    {
        return Run(async () =>
        {
            var minutes = Minutes(duration, duration_unit, clear: true);
            var deadline = Deadline(deadline_date, clear: true);
            Item item;
            List<Context> wanted = [];
            Guid? projectId = null;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = Db(scope);
                item = await ItemAsync(db, task_id, open: true);
                if (labels is not null)
                {
                    var contexts = await db.Contexts.ToListAsync();
                    wanted = labels
                        .Select(name => Context(contexts, name))
                        .DistinctBy(c => c.Id)
                        .ToList();
                }

                if (project_id is { Length: > 0 } && !IsInbox(project_id))
                {
                    projectId = Project(
                        await db.Projects.ToListAsync(),
                        project_id).Id;
                }
            }

            var newPriority = priority is { } p
                ? Priority(p)
                : (Priority?)null;
            var named = new List<string>();
            AddIf(named, content is not null, "title");
            AddIf(named, description is not null, "notes");
            AddIf(named, newPriority is not null, "priority");
            AddIf(named, minutes.Given, "duration");
            AddIf(named, deadline.Given, "deadline");
            ItemState? list = null;
            if (project_id is { Length: > 0 })
            {
                named.Add("projectId");
                if (projectId is null)
                {
                    list = ItemState.Inbox;
                    named.Add("list");
                }
                else if (item.State == ItemState.Inbox)
                {
                    // Filed in a project, as Todoist moves it out of its
                    // inbox.
                    list = ItemState.NextAction;
                    named.Add("list");
                }
            }

            if (named.Count == 0 && labels is null)
            {
                return "No changes specified.";
            }

            var route = Route(item.Id);
            if (named.Count > 0)
            {
                await writes.RunAsync<ItemPatch, ItemView>(
                    "PATCH",
                    $"/api/items/{item.Id}",
                    new ItemPatch
                    {
                        Title = content,
                        Notes = description,
                        Priority = newPriority,
                        ProjectId = projectId,
                        List = list,
                        Duration = minutes.Value,
                        Deadline = deadline.Value,
                    },
                    named,
                    route,
                    "Edit item",
                    WhileOpen<ItemPatch>(ItemEndpoints.EditAsync));
            }

            if (labels is not null)
            {
                var had = item.Contexts.Select(c => c.Id).ToHashSet();
                var keep = wanted.Select(c => c.Id).ToHashSet();
                foreach (var context in wanted.Where(c => !had.Contains(c.Id)))
                {
                    await ContextWriteAsync(item.Id, context.Id, add: true);
                }

                foreach (var id in had.Where(id => !keep.Contains(id)))
                {
                    await ContextWriteAsync(item.Id, id, add: false);
                }
            }

            return "Updated: " + await LineAsync(item.Id);
        });
    }

    [McpServerTool(Name = "complete_task", Destructive = false)]
    [Description(
        "Complete a task. A repeating one moves on to its next"
        + " occurrence.")]
    public Task<CallToolResult> CompleteTask(
        [Description("The item's id.")] string task_id)
    {
        return Run(async () =>
        {
            Item item;
            await using (var scope = scopes.CreateAsyncScope())
            {
                item = await ItemAsync(Db(scope), task_id, open: true);
            }

            var occurrence = item.Recurrence is null
                ? null
                : item.OccurrenceDate;
            await writes.RunAsync<CompleteRequest, ItemView>(
                "POST",
                $"/api/items/{item.Id}/complete",
                new CompleteRequest { Occurrence = occurrence },
                occurrence is null ? [] : ["occurrence"],
                Route(item.Id),
                "Complete item",
                ItemEndpoints.CompleteAsync);
            return $"Completed: {item.Title}";
        });
    }

    [McpServerTool(Name = "delete_task")]
    [Description(
        "Delete a task. It can be brought back by undoing the change"
        + " in Nudge.")]
    public Task<CallToolResult> DeleteTask(
        [Description("The item's id.")] string task_id)
    {
        return Run(async () =>
        {
            Item item;
            await using (var scope = scopes.CreateAsyncScope())
            {
                item = await ItemAsync(Db(scope), task_id, open: true);
            }

            await writes.RunAsync<NoBody, ItemView>(
                "DELETE",
                $"/api/items/{item.Id}",
                NoBody.Value,
                [],
                Route(item.Id),
                "Delete item",
                WhileOpen<NoBody>(ItemEndpoints.DeleteAsync));
            return $"Deleted: {item.Title}";
        });
    }

    [McpServerTool(Name = "reschedule_tasks")]
    [Description(
        "Move one or more tasks to a new date, optionally at a time."
        + " A repeating task keeps its rule; one without a new time"
        + " keeps its time. High-priority (p1) tasks are refused with"
        + " PriorityProtectedError. At most 8 tasks a call. One result"
        + " line per task: ✓ or ✗.")]
    public Task<CallToolResult> RescheduleTasks(
        [Description("The tasks and where to move them.")]
        List<RescheduleEntry> tasks)
    {
        return Run(async () =>
        {
            if (tasks is { Count: > MaxRescheduled })
            {
                throw Error(
                    $"nothing was moved. {tasks.Count} tasks is too many"
                    + $" for one call; the limit is {MaxRescheduled}. Agree"
                    + " on one group with the user, move it, then talk"
                    + " through the next.");
            }

            var results = new List<string>();
            foreach (var entry in tasks ?? [])
            {
                var name = entry?.TaskId ?? "(no task_id)";
                try
                {
                    results.Add("✓ " + await RescheduleAsync(entry));
                }
                catch (McpException e)
                {
                    results.Add($"✗ {name}: {Unprefixed(e.Message)}");
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // The others are still moved and reported.
                    logger.LogError(e, "reschedule_tasks failed for one task");
                    results.Add($"✗ {name}: {InternalError}");
                }
            }

            return string.Join("\n", results);
        });
    }

    private async Task<string> RescheduleAsync(RescheduleEntry? entry)
    {
        if (entry is null)
        {
            throw Error("The entry is empty; give task_id and date.");
        }

        Item item;
        await using (var scope = scopes.CreateAsyncScope())
        {
            item = await ItemAsync(Db(scope), entry.TaskId, open: true);
        }

        if (item.Priority == Core.Priority.High)
        {
            throw Error(PriorityProtected(item));
        }

        var date = Date(entry.Date, "date");
        TimeOnly? time = null;
        if (entry.Time is { Length: > 0 } text)
        {
            time = TimeOnly.TryParseExact(
                text,
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed)
                ? parsed
                : throw Error($"time '{text}' is not HH:MM.");
        }

        var target = $"'{item.Title}' -> {TaskText.Date(date)}"
            + (time is { } t ? " " + TaskText.Time(t) : "");

        // Already there: left alone, as planning-agent's Todoist code
        // leaves it.
        if (time is null && item.DueDate == date)
        {
            return target;
        }

        await writes.RunAsync<DueInput, ItemView>(
            "PUT",
            $"/api/items/{item.Id}/due",
            new DueInput { Date = date, Time = time },
            time is null ? ["date"] : ["date", "time"],
            Route(item.Id),
            "Reschedule item",
            WhileOpen<DueInput>(
                write => ItemEndpoints.RescheduleAsync(
                    write,
                    keepOmitted: true),
                // Raised since it was read, it is refused all the same.
                check: current => current.Priority == Core.Priority.High
                    ? PriorityProtected(current)
                    : null));
        return target;
    }

    private static string PriorityProtected(Item item)
    {
        return $"PriorityProtectedError: Refusing to reschedule p1 task"
            + $" '{item.Title}' ({item.Id}): p1 tasks are not"
            + " auto-rescheduled. Lower the priority or move it by"
            + " hand.";
    }

    /// <summary>
    /// The REST work, run only if the item, as the write's own
    /// transaction reads it, is still open and passes
    /// <paramref name="check"/>. The tool read the item before the
    /// write began, and another request may have changed it since.
    /// </summary>
    /// <param name="check">The reason to refuse the item, or
    /// null.</param>
    private static Func<Write<TBody>, Task<WriteOutcome<ItemView>>>
        WhileOpen<TBody>(
            Func<Write<TBody>, Task<WriteOutcome<ItemView>>> work,
            Func<Item, string?>? check = null)
    {
        return async write =>
        {
            var id = write.RouteGuid("id");

            // Not there, it is left to the work's own answer.
            if (await write.Db.Items.SingleOrDefaultAsync(i => i.Id == id)
                is { } item)
            {
                if (item.IsCompleted)
                {
                    throw ApiProblem.Conflict(Completed(item.Id));
                }

                if (check?.Invoke(item) is { } refusal)
                {
                    throw ApiProblem.Conflict(refusal);
                }
            }

            return await work(write);
        };
    }

    private static string Completed(Guid id)
    {
        return $"The task {id} is completed.";
    }

    private Task ContextWriteAsync(
        Guid itemId,
        Guid contextId,
        bool add)
    {
        var route = Route(itemId);
        route["contextId"] = contextId.ToString();
        return writes.RunAsync<NoBody, ItemView>(
            add ? "PUT" : "DELETE",
            $"/api/items/{itemId}/contexts/{contextId}",
            NoBody.Value,
            [],
            route,
            add ? "Add context to item" : "Remove context from item",
            WhileOpen<NoBody>(
                add
                    ? ItemEndpoints.AddContextAsync
                    : ItemEndpoints.RemoveContextAsync));
    }

    private async Task<string> LineAsync(Guid id)
    {
        await using var scope = scopes.CreateAsyncScope();
        var item = await Db(scope).Items.SingleAsync(i => i.Id == id);
        return TaskText.Line(item, Today());
    }

    private string Lines(IEnumerable<Item> items)
    {
        var today = Today();
        var lines = items
            .OrderBy(item => item.DueDate ?? DateOnly.MaxValue)
            .ThenBy(item => item.DueTime ?? TimeOnly.MinValue)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id.ToString(), StringComparer.Ordinal)
            .Select(item => TaskText.Line(item, today))
            .ToList();
        return lines.Count == 0 ? NoTasks : string.Join("\n", lines);
    }

    private static NudgeDbContext Db(AsyncServiceScope scope)
    {
        return scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
    }

    private static async Task<List<Item>> OpenItemsAsync(NudgeDbContext db)
    {
        // Every project is read, so that each item's project knows its
        // parents.
        await db.Projects.LoadAsync();
        return (await db.Items.ToListAsync())
            .Where(item => !item.IsCompleted)
            .ToList();
    }

    /// <param name="open">True for a write: a finished item is
    /// refused, as Todoist refuses a closed task.</param>
    private static async Task<Item> ItemAsync(
        NudgeDbContext db,
        string? taskId,
        bool open = false)
    {
        await db.Projects.LoadAsync();
        var item = Guid.TryParse(taskId, out var id)
            ? await db.Items.SingleOrDefaultAsync(item => item.Id == id)
            : null;
        if (item is null)
        {
            throw Error($"There is no task {taskId}, or it was deleted.");
        }

        return open && item.IsCompleted
            ? throw Error(Completed(item.Id))
            : item;
    }

    private static Project Project(
        IReadOnlyList<Project> projects,
        string projectId)
    {
        return Guid.TryParse(projectId, out var id)
            && projects.SingleOrDefault(p => p.Id == id) is { } project
            ? project
            : throw Error(
                $"There is no project {projectId}. Use an id from"
                + $" get_projects, or \"{TaskText.InboxId}\".");
    }

    private static Context Context(
        IReadOnlyList<Context> contexts,
        string? name)
    {
        return ContextName.Find(contexts, name?.Trim() ?? "", Error)
            ?? throw Error(
                $"There is no context (label) '{name}'. The contexts are: "
                + (contexts.Count == 0
                    ? "none."
                    : string.Join(
                        ", ",
                        contexts
                            .Select(c => c.Name)
                            .Order(StringComparer.OrdinalIgnoreCase))
                        + "."));
    }

    private static Priority Priority(int priority)
    {
        try
        {
            return TaskText.FromTodoist(priority);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw Error(
                "priority must be 1 (p4, lowest) to 4 (p1, highest).");
        }
    }

    private const string DurationHelp =
        "How long it takes: a whole number of duration_unit, up to a"
        + " week.";

    private const string DurationUnitHelp =
        "\"minute\" (the default) or \"day\".";

    private const string DeadlineHelp =
        "The day it must be done by, YYYY-MM-DD, \"today\" or"
        + " \"tomorrow\"; apart from the due date.";

    /// <summary>The duration asked for, in minutes; with
    /// <paramref name="clear"/>, 0 asks to clear it.</summary>
    private static Wanted<int?> Minutes(
        int? amount,
        string? unit,
        bool clear = false)
    {
        var perUnit = (unit?.Trim().ToLowerInvariant() ?? "minute") switch
        {
            "minute" or "minutes" => 1,
            "day" or "days" => 24 * 60,
            _ => throw Error(
                $"duration_unit '{unit}' is not \"minute\" or \"day\"."),
        };
        if (amount is not { } given)
        {
            return unit is null
                ? default
                : throw Error("duration_unit needs a duration.");
        }

        if (clear && given == 0)
        {
            return new Wanted<int?>(true, null);
        }

        var minutes = (long)given * perUnit;
        return minutes is >= 1 and <= Item.MaxDurationMinutes
            ? new Wanted<int?>(true, (int)minutes)
            : throw Error(
                "duration must come to 1 minute to a week"
                + (clear ? ", or be 0 to clear it." : "."));
    }

    /// <summary>The deadline asked for; with
    /// <paramref name="clear"/>, "none" asks to clear it.</summary>
    private Wanted<DateOnly?> Deadline(
        string? text,
        bool clear = false)
    {
        if (text is null)
        {
            return default;
        }

        return clear && text.Trim().Equals(
            "none",
            StringComparison.OrdinalIgnoreCase)
            ? new Wanted<DateOnly?>(true, null)
            : new Wanted<DateOnly?>(true, Date(text, "deadline_date"));
    }

    /// <summary>A value a tool was or was not given; given, it may
    /// be null to clear.</summary>
    private readonly record struct Wanted<T>(
        bool Given,
        T Value);

    private DateOnly Date(
        string? text,
        string name)
    {
        if (text is null)
        {
            throw Error($"{name} is required.");
        }

        var today = Today();
        return text.Trim().ToLowerInvariant() switch
        {
            "today" => today,
            "tomorrow" => today.AddDays(1),
            var other => DateOnly.TryParseExact(
                other,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date)
                ? date
                : throw Error(
                    $"{name} '{text}' is not YYYY-MM-DD, today or"
                    + " tomorrow."),
        };
    }

    private DateTime OwnerNow()
    {
        return TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone.Zone)
            .DateTime;
    }

    private DateOnly Today()
    {
        return DateOnly.FromDateTime(OwnerNow());
    }

    private static bool IsInbox(string projectId)
    {
        return string.Equals(
            projectId.Trim(),
            TaskText.InboxId,
            StringComparison.OrdinalIgnoreCase);
    }

    private static RouteValueDictionary Route(Guid id)
    {
        return new RouteValueDictionary { ["id"] = id.ToString() };
    }

    private static void AddIf(
        List<string> named,
        bool given,
        string name)
    {
        if (given)
        {
            named.Add(name);
        }
    }

    /// <summary>The tool's text, or its refusal as an error result
    /// whose text is the refusal's own.</summary>
    private async Task<CallToolResult> Run(Func<Task<string>> tool)
    {
        try
        {
            return Text(await tool(), error: false);
        }
        catch (McpException refused)
        {
            return Text(refused.Message, error: true);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Logged here, and not sent: it may name data or code.
            logger.LogError(e, "An MCP tool failed");
            return Text("Error: " + InternalError, error: true);
        }
    }

    private static CallToolResult Text(
        string text,
        bool error)
    {
        return new CallToolResult
        {
            Content = [new TextContentBlock { Text = text }],
            IsError = error,
        };
    }

    private static McpException Error(string message)
    {
        return new McpException("Error: " + message);
    }

    private static string Unprefixed(string message)
    {
        return message.StartsWith("Error: ", StringComparison.Ordinal)
            ? message["Error: ".Length..]
            : message;
    }
}
