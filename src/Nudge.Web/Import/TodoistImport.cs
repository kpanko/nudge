using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nudge.Core;
using Nudge.Core.Import;
using Nudge.Web.Data;

namespace Nudge.Web.Import;

/// <summary>The kinds of <see cref="TodoistLink"/>.</summary>
public static class TodoistKinds
{
    public const string Project = "project";
    public const string Section = "section";
    public const string Label = "label";
    public const string Item = "item";
}

/// <summary>How the import places things.</summary>
/// <param name="Zone">The owner's time zone, for due times given as
/// an instant and for completing items.</param>
/// <param name="Now">When the import runs.</param>
/// <param name="WaitingFor">Names of Todoist projects, sections or
/// labels whose open tasks go on Waiting for (case ignored).</param>
/// <param name="Someday">The same, for Someday.</param>
public sealed record TodoistImportOptions(
    TimeZoneInfo Zone,
    DateTimeOffset Now,
    IReadOnlyCollection<string> WaitingFor,
    IReadOnlyCollection<string> Someday);

/// <summary>One line of the report.</summary>
/// <param name="Kind">What happened, such as <c>created</c> or
/// <c>kept</c>.</param>
/// <param name="What">project, section, label or item.</param>
/// <param name="TodoistId">Todoist's id, or a label's name.</param>
/// <param name="Name">The title or name. The report holds the
/// owner's data, so it goes to standard output only, never to a log.
/// </param>
/// <param name="Detail">Why, in a few words.</param>
public sealed record TodoistReportLine(
    string Kind,
    string What,
    string TodoistId,
    string Name,
    string Detail);

/// <summary>
/// Brings the owner's live Todoist data into Nudge: projects (with
/// nesting), sections (as projects under their project), labels (as
/// contexts) and open tasks (as items), with priorities, due dates,
/// repeat rules, reminders, descriptions and comments. Run again, it
/// updates what it imported before instead of making it twice.
/// </summary>
/// <remarks>
/// <para>
/// It only changes the context; the caller sets
/// <see cref="NudgeDbContext.Source"/>, holds the transaction, and
/// saves (or, for a dry run, does not). Everything lands in one
/// change, which one undo takes back, links included.
/// </para>
/// <para>
/// On a second run each field of each row is compared three ways:
/// what Todoist has now, what the import last wrote (kept in the
/// row's <see cref="TodoistLink"/>), and what Nudge has now. If
/// Todoist has not changed it, nothing happens. If Nudge still holds
/// what the import wrote, Todoist's value is brought in. If both
/// changed, Nudge's edit is kept and the report says so. Items that
/// were completed or deleted in Nudge are left alone.
/// </para>
/// <para>
/// A task that has gone from Todoist since the last import is
/// looked up on its own: if it was completed there, it is completed
/// here; if it was deleted, it is deleted here. Either only if
/// nothing about it was changed in Nudge; otherwise it is reported.
/// </para>
/// </remarks>
public sealed class TodoistImport(
    NudgeDbContext db,
    TodoistImportOptions options)
{
    private const string Untitled = "(untitled)";

    private readonly List<TodoistReportLine> _report = [];
    private readonly Dictionary<(string Kind, string Id), TodoistLink>
        _links = [];
    private readonly Dictionary<Guid, Project> _projects = [];
    private readonly Dictionary<Guid, Context> _contexts = [];

    // Todoist project or section id to the Nudge project it became;
    // null where its items have no project (it was deleted in Nudge).
    private readonly Dictionary<string, Project?> _projectFor = [];

    // Todoist names (projects, sections) for placing items on lists.
    private readonly Dictionary<string, string> _todoistNames = [];

    // Label name, lower case, to its context; null where the
    // context was deleted in Nudge.
    private readonly Dictionary<string, Context?> _contextFor = [];

    public IReadOnlyList<TodoistReportLine> Report => _report;

    /// <summary>
    /// The Todoist ids of tasks imported before that are not among
    /// the open tasks of <paramref name="snapshot"/>: the ones to ask
    /// Todoist about, before <see cref="RunAsync"/>, so that no
    /// transaction is held open while Todoist answers.
    /// </summary>
    public static async Task<List<string>> GoneTaskIdsAsync(
        NudgeDbContext db,
        TodoistSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var open = snapshot.Items
            .Where(task => !task.Checked && !task.IsDeleted)
            .Select(task => task.Id)
            .ToHashSet();
        var linked = await db.TodoistLinks
            .AsNoTracking()
            .Where(link => link.Kind == TodoistKinds.Item)
            .Select(link => link.TodoistId)
            .ToListAsync(cancellationToken);
        return linked.Where(id => !open.Contains(id)).ToList();
    }

    /// <summary>
    /// Makes the changes in the context, without saving them, from a
    /// snapshot and the fates of gone tasks, both read from Todoist
    /// beforehand.
    /// </summary>
    /// <param name="fates">What became of the tasks
    /// <see cref="GoneTaskIdsAsync"/> named; a task missing from it
    /// counts as unknown.</param>
    public async Task RunAsync(
        TodoistSnapshot snapshot,
        IReadOnlyDictionary<string, TodoistFate> fates,
        CancellationToken cancellationToken)
    {

        foreach (var link in await db.TodoistLinks.ToListAsync(
                     cancellationToken))
        {
            _links[(link.Kind, link.TodoistId)] = link;
        }

        foreach (var project in await db.Projects
                     .IgnoreQueryFilters()
                     .ToListAsync(cancellationToken))
        {
            _projects[project.Id] = project;
        }

        foreach (var context in await db.Contexts
                     .IgnoreQueryFilters()
                     .ToListAsync(cancellationToken))
        {
            _contexts[context.Id] = context;
        }

        var inbox = snapshot.User?.InboxProjectId
            ?? snapshot.Projects.FirstOrDefault(p => p.InboxProject)?.Id;

        ImportProjects(snapshot, inbox);
        ImportSections(snapshot, inbox);
        ImportLabels(snapshot);
        var seen = await ImportItemsAsync(
            snapshot,
            inbox,
            cancellationToken);
        await HandleGoneAsync(seen, fates, cancellationToken);
    }

    private void ImportProjects(
        TodoistSnapshot snapshot,
        string? inbox)
    {
        var active = snapshot.Projects
            .Where(p => !p.IsArchived && !p.IsDeleted && p.Id != inbox)
            .ToDictionary(p => p.Id);
        foreach (var skipped in snapshot.Projects.Where(
                     p => (p.IsArchived || p.IsDeleted) && p.Id != inbox))
        {
            Say("skipped", TodoistKinds.Project, skipped.Id, skipped.Name,
                skipped.IsDeleted ? "deleted in Todoist" : "archived");
        }

        // Parents first, so each project's parent is already placed.
        var done = new HashSet<string>();
        void Place(TodoistProject project, int depth)
        {
            if (done.Contains(project.Id))
            {
                return;
            }

            Project? parent = null;
            if (project.ParentId is { } parentId
                && active.TryGetValue(parentId, out var parentProject)
                && depth < 100)
            {
                Place(parentProject, depth + 1);
                parent = _projectFor.GetValueOrDefault(parentId);
            }

            done.Add(project.Id);
            _todoistNames[project.Id] = project.Name;
            _projectFor[project.Id] = ImportProject(
                TodoistKinds.Project,
                project.Id,
                project.Name,
                parent);
        }

        foreach (var project in active.Values.OrderBy(p => p.ChildOrder))
        {
            Place(project, 0);
        }
    }

    private void ImportSections(
        TodoistSnapshot snapshot,
        string? inbox)
    {
        foreach (var section in snapshot.Sections)
        {
            if (section.IsArchived || section.IsDeleted)
            {
                Say("skipped", TodoistKinds.Section, section.Id,
                    section.Name,
                    section.IsDeleted ? "deleted in Todoist" : "archived");
                continue;
            }

            if (section.ProjectId == inbox)
            {
                // The inbox is a list, not a project; its sections
                // have nothing to sit under. Their tasks go to the
                // inbox.
                Say("note", TodoistKinds.Section, section.Id, section.Name,
                    "a section of the inbox; its tasks go to the inbox");
                continue;
            }

            if (!_projectFor.TryGetValue(section.ProjectId, out var parent))
            {
                Say("skipped", TodoistKinds.Section, section.Id,
                    section.Name, "its project was not imported");
                continue;
            }

            _todoistNames[section.Id] = section.Name;
            _projectFor[section.Id] = parent is null
                ? null
                : ImportProject(
                    TodoistKinds.Section,
                    section.Id,
                    section.Name,
                    parent);
        }
    }

    /// <summary>The Nudge project for one Todoist project or section,
    /// made, linked or brought up to date.</summary>
    private Project? ImportProject(
        string kind,
        string id,
        string name,
        Project? parent)
    {
        var title = Title(name);
        var incoming = new Dictionary<string, string>
        {
            ["name"] = title,
            ["parent"] = Id(parent?.Id),
        };

        if (_links.TryGetValue((kind, id), out var link))
        {
            if (!_projects.TryGetValue(link.TargetId, out var linked)
                || linked.IsDeleted)
            {
                Say("left", kind, id, title,
                    "deleted in Nudge; its tasks go to no project");
                return null;
            }

            var current = new Dictionary<string, string>
            {
                ["name"] = linked.Name,
                ["parent"] = Id(linked.Parent?.Id),
            };
            var last = Read(link);
            var apply = Merge(link, incoming, current, kind, id, title);
            if (apply.Contains("name"))
            {
                linked.Name = title;
            }

            if (apply.Contains("parent"))
            {
                try
                {
                    linked.MoveUnder(parent);
                }
                catch (InvalidOperationException e)
                {
                    apply.Remove("parent");
                    Revert(link, last, ["parent"]);
                    Say("kept", kind, id, title,
                        "not moved: " + e.Message);
                }
            }

            Updated(apply, kind, id, title);
            return linked;
        }

        // A project of the same name in the same place, made by hand
        // before the import, is taken over rather than doubled.
        var existing = _projects.Values.FirstOrDefault(
            p => !p.IsDeleted
                && p.Parent == parent
                && string.Equals(
                    p.Name,
                    title,
                    StringComparison.OrdinalIgnoreCase)
                && !_links.Values.Any(l => l.TargetId == p.Id));
        var project = existing ?? new Project(title, parent);
        if (existing is null)
        {
            db.Projects.Add(project);
            _projects[project.Id] = project;
            Say("created", kind, id, title, "");
        }
        else
        {
            // Todoist's name is what counts as imported, so a later
            // run does not rename the project to it.
            Say("linked", kind, id, title,
                "a Nudge project of that name already existed");
        }

        AddLink(kind, id, project.Id, incoming);
        return project;
    }

    private void ImportLabels(TodoistSnapshot snapshot)
    {
        var names = snapshot.Labels
            .Where(label => !label.IsDeleted)
            .Select(label => label.Name)
            .Concat(snapshot.Items
                .Where(task => !task.Checked && !task.IsDeleted)
                .SelectMany(task => task.Labels))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .DistinctBy(name => name.ToLowerInvariant());
        foreach (var name in names)
        {
            var key = name.ToLowerInvariant();
            if (_links.TryGetValue((TodoistKinds.Label, key), out var link))
            {
                if (_contexts.TryGetValue(link.TargetId, out var linked)
                    && !linked.IsDeleted)
                {
                    _contextFor[key] = linked;
                }
                else
                {
                    _contextFor[key] = null;
                    Say("left", TodoistKinds.Label, key, name,
                        "deleted in Nudge; not given to items");
                }

                continue;
            }

            var existing = _contexts.Values.FirstOrDefault(
                c => !c.IsDeleted
                    && string.Equals(
                        c.Name,
                        name,
                        StringComparison.OrdinalIgnoreCase));
            var context = existing ?? new Context(name);
            if (existing is null)
            {
                db.Contexts.Add(context);
                _contexts[context.Id] = context;
                Say("created", TodoistKinds.Label, key, name, "a context");
            }
            else
            {
                Say("linked", TodoistKinds.Label, key, name,
                    "a context of that name already existed");
            }

            _contextFor[key] = context;
            AddLink(
                TodoistKinds.Label,
                key,
                context.Id,
                new Dictionary<string, string> { ["name"] = context.Name });
        }
    }

    /// <summary>Imports the open tasks; returns their ids.</summary>
    private async Task<HashSet<string>> ImportItemsAsync(
        TodoistSnapshot snapshot,
        string? inbox,
        CancellationToken cancellationToken)
    {
        var open = snapshot.Items
            .Where(task => !task.Checked && !task.IsDeleted)
            .ToList();
        var titles = open.ToDictionary(task => task.Id, task => task.Content);
        var reminders = snapshot.Reminders
            .Where(r => !r.IsDeleted)
            .ToLookup(r => r.ItemId);
        var comments = snapshot.Notes
            .Where(n => !n.IsDeleted)
            .ToLookup(n => n.ItemId);
        var monthFirst = snapshot.User?.DateFormat != 0;

        var linkedIds = _links.Values
            .Where(l => l.Kind == TodoistKinds.Item)
            .Select(l => l.TargetId)
            .ToList();
        var items = await db.Items
            .IgnoreQueryFilters()
            .Where(item => linkedIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        var seen = new HashSet<string>();
        foreach (var task in open)
        {
            seen.Add(task.Id);
            var title = Title(task.Content);
            var wanted = WantedFor(
                task,
                inbox,
                titles,
                reminders[task.Id],
                comments[task.Id],
                monthFirst);
            if (wanted is null)
            {
                continue;
            }

            if (_links.TryGetValue((TodoistKinds.Item, task.Id), out var link))
            {
                if (!items.TryGetValue(link.TargetId, out var linked)
                    || linked.IsDeleted
                    || linked.IsCompleted)
                {
                    // Finished or deleted here: the owner's call.
                    continue;
                }

                var last = Read(link);
                var apply = Merge(
                    link,
                    wanted.Fields,
                    Fields(linked),
                    TodoistKinds.Item,
                    task.Id,
                    title);
                var failed = Apply(linked, wanted, apply, task.Id, title);
                apply.ExceptWith(failed);
                Revert(link, last, failed);
                Updated(apply, TodoistKinds.Item, task.Id, title);
                continue;
            }

            var item = new Item(title);
            Apply(item, wanted, wanted.Fields.Keys.ToHashSet(), task.Id,
                title);
            db.Items.Add(item);
            Say("created", TodoistKinds.Item, task.Id, title, "");

            // What was actually written, which may fall short of what
            // was wanted (a rule with no occurrence left).
            AddLink(TodoistKinds.Item, task.Id, item.Id, Fields(item));
        }

        return seen;
    }

    /// <summary>What an item should hold, field by field, as text;
    /// or null if the task cannot be placed.</summary>
    private Wanted? WantedFor(
        TodoistTask task,
        string? inbox,
        Dictionary<string, string> titles,
        IEnumerable<TodoistReminder> reminders,
        IEnumerable<TodoistComment> comments,
        bool monthFirst)
    {
        var title = Title(task.Content);
        Project? project = null;
        var inInbox = task.ProjectId == inbox;
        if (!inInbox)
        {
            var placeId = task.SectionId is { } section
                && _projectFor.ContainsKey(section)
                    ? section
                    : task.ProjectId;
            if (!_projectFor.TryGetValue(placeId, out project))
            {
                Say("skipped", TodoistKinds.Item, task.Id, title,
                    "its project was not imported (archived?)");
                return null;
            }
        }

        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(task.Description))
        {
            notes.Add(task.Description.Trim());
        }

        if (task.ParentId is { } parentId
            && titles.TryGetValue(parentId, out var parentTitle))
        {
            notes.Add("Subtask of: " + Title(parentTitle));
        }

        if (task.Deadline is { Date.Length: > 0 } deadline)
        {
            notes.Add("Deadline in Todoist: " + deadline.Date);
            Say("note", TodoistKinds.Item, task.Id, title,
                "its deadline is in the notes");
        }

        if (task.Duration is { Amount: > 0 } duration)
        {
            Say("note", TodoistKinds.Item, task.Id, title,
                $"its duration ({duration.Amount} {duration.Unit}) was"
                + " left out");
        }

        // The due date and repeat rule.
        var due = "";
        var repeat = "";
        if (task.Due is { } todoistDue)
        {
            if (ParseDue(todoistDue.Date) is not { } when)
            {
                Say("note", TodoistKinds.Item, task.Id, title,
                    $"its due date '{todoistDue.Date}' was not understood");
                notes.Add("Due in Todoist: " + todoistDue.Date);
            }
            else
            {
                due = Due(when.Date, when.Time);
                if (todoistDue.IsRecurring)
                {
                    var text = todoistDue.String ?? "";
                    var result = todoistDue.Lang is null or "en"
                        ? TodoistRecurrence.Translate(text, monthFirst)
                        : null;
                    if (result is { Repeat: { } r }
                        && StartFor(r.Rule, r.Mode, when.Date) is not null)
                    {
                        repeat = Repeat(r.Rule, r.Mode);
                    }
                    else if (result is { Repeat: not null })
                    {
                        notes.Add("Repeats in Todoist: " + text);
                        Say("repeat", TodoistKinds.Item, task.Id, title,
                            $"'{text}' has no occurrence left from"
                            + $" {when.Date:yyyy-MM-dd}; imported without"
                            + " a repeat rule");
                    }
                    else
                    {
                        notes.Add("Repeats in Todoist: " + text);
                        Say("repeat", TodoistKinds.Item, task.Id, title,
                            $"'{text}' not understood"
                            + (result?.Refusal is { } why
                                ? ": " + why
                                : " (not English)")
                            + "; imported without a repeat rule");
                    }
                }
            }
        }

        var written = comments
            .OrderBy(c => c.PostedAt, StringComparer.Ordinal)
            .Select(Comment)
            .Where(c => c.Length > 0)
            .ToList();
        if (written.Count > 0)
        {
            notes.Add(
                "Comments from Todoist:\n"
                + string.Join('\n', written));
        }

        // Reminders, as Nudge keeps them.
        var reminderTexts = new List<string>();
        foreach (var reminder in reminders)
        {
            if (ReminderText(reminder, due) is { } text)
            {
                reminderTexts.Add(text);
            }
            else
            {
                Say("note", TodoistKinds.Item, task.Id, title,
                    $"a {reminder.Type} reminder was left out");
            }
        }

        var contexts = task.Labels
            .Select(name => _contextFor.GetValueOrDefault(
                name.Trim().ToLowerInvariant()))
            .OfType<Context>()
            .Select(c => c.Id)
            .ToList();

        var fields = new Dictionary<string, string>
        {
            ["title"] = title,
            ["notes"] = string.Join("\n\n", notes),
            ["state"] = State(task, inInbox).ToString(),
            ["priority"] = Priority(task.Priority).ToString(),
            ["project"] = Id(project?.Id),
            ["contexts"] = Ids(contexts),
            ["repeat"] = repeat,
            ["due"] = due,
            ["reminders"] = string.Join(
                ',',
                reminderTexts.Distinct().Order(StringComparer.Ordinal)),
        };
        return new Wanted(fields, project);
    }

    private ItemState State(
        TodoistTask task,
        bool inInbox)
    {
        if (inInbox)
        {
            return ItemState.Inbox;
        }

        var names = new List<string>(task.Labels);
        if (_todoistNames.TryGetValue(task.ProjectId, out var projectName))
        {
            names.Add(projectName);
        }

        if (task.SectionId is { } section
            && _todoistNames.TryGetValue(section, out var sectionName))
        {
            names.Add(sectionName);
        }

        bool Named(IReadOnlyCollection<string> list) =>
            names.Any(n => list.Contains(
                n.Trim(),
                StringComparer.OrdinalIgnoreCase));

        if (Named(options.WaitingFor))
        {
            return ItemState.WaitingFor;
        }

        return Named(options.Someday)
            ? ItemState.Someday
            : ItemState.NextAction;
    }

    /// <summary>Todoist's API counts priority backwards: 4 is p1.
    /// </summary>
    private static Priority Priority(int todoist) => todoist switch
    {
        4 => Core.Priority.High,
        3 => Core.Priority.Medium,
        2 => Core.Priority.Low,
        _ => Core.Priority.None,
    };

    /// <summary>Writes the fields named in <paramref name="apply"/>;
    /// returns the ones that could not be written.</summary>
    private HashSet<string> Apply(
        Item item,
        Wanted wanted,
        HashSet<string> apply,
        string taskId,
        string title)
    {
        var fields = wanted.Fields;
        var failed = new HashSet<string>();
        if (apply.Contains("title"))
        {
            item.Title = fields["title"];
        }

        if (apply.Contains("notes"))
        {
            item.Notes = fields["notes"];
        }

        if (apply.Contains("state"))
        {
            item.State = Enum.Parse<ItemState>(fields["state"]);
        }

        if (apply.Contains("priority"))
        {
            item.Priority = Enum.Parse<Priority>(fields["priority"]);
        }

        if (apply.Contains("project"))
        {
            item.Project = wanted.Project;
        }

        if (apply.Contains("contexts"))
        {
            var ids = fields["contexts"]
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(Guid.Parse)
                .ToHashSet();
            foreach (var context in item.Contexts.ToList())
            {
                if (!context.IsDeleted && !ids.Contains(context.Id))
                {
                    item.RemoveContext(context);
                }
            }

            foreach (var id in ids)
            {
                item.AddContext(_contexts[id]);
            }
        }

        var (dueDate, dueTime) = (item.DueDate, item.DueTime);
        var wantDue = ParseDue(fields["due"]);
        if (apply.Contains("repeat"))
        {
            var repeat = fields["repeat"];
            if (repeat.Length == 0)
            {
                item.StopRepeating();
            }
            else if (wantDue is { } start)
            {
                // Where the due date was edited here and is kept, the
                // series is placed from that date instead.
                var keepDue = !apply.Contains("due") && dueDate is not null;
                var (rule, mode) = ParseRepeat(repeat);
                var from = keepDue ? dueDate!.Value : start.Date;
                if (!Place(item, rule, mode, from))
                {
                    failed.Add("repeat");
                    Say("repeat", TodoistKinds.Item, taskId, title,
                        $"'{rule}' has no occurrence left; its rule was"
                        + " not changed");
                }

                if (keepDue)
                {
                    item.SetDue(dueDate!.Value, dueTime);
                }
            }
        }

        if (apply.Contains("due"))
        {
            if (wantDue is { } due)
            {
                // A repeating item Todoist moved on (completed there,
                // or postponed): the rule's own day moves with it.
                if (item.Recurrence is { } recurrence
                    && !apply.Contains("repeat")
                    && !Place(item, recurrence.Rule, recurrence.Mode, due.Date))
                {
                    failed.Add("due");
                    Say("kept", TodoistKinds.Item, taskId, title,
                        "the new due date is past the end of its repeat"
                        + " rule; due date not changed");
                }
                else
                {
                    item.SetDue(due.Date, due.Time);
                }
            }
            else if (item.Recurrence is null)
            {
                item.ClearDue();
            }
            else
            {
                // Todoist dropped the date, but the item still repeats
                // here (its rule was edited in Nudge and kept).
                failed.Add("due");
            }
        }

        if (apply.Contains("reminders"))
        {
            foreach (var reminder in item.Reminders.ToList())
            {
                item.RemoveReminder(reminder);
            }

            foreach (var text in fields["reminders"].Split(
                         ',',
                         StringSplitOptions.RemoveEmptyEntries))
            {
                item.AddReminder(ParseReminder(text));
            }
        }

        return failed;
    }

    /// <summary>
    /// Makes the item repeat by the rule with the occurrence on or
    /// just before <paramref name="due"/>; false, leaving it as it
    /// was, if the rule has none. The caller sets the due date.
    /// </summary>
    private static bool Place(
        Item item,
        RecurrenceRule rule,
        RecurrenceMode mode,
        DateOnly due)
    {
        if (StartFor(rule, mode, due) is not { } start)
        {
            return false;
        }

        item.Repeat(rule, mode, start);
        return true;
    }

    /// <summary>
    /// The day the rule places the occurrence that is due on
    /// <paramref name="due"/>: that day itself if the rule allows it,
    /// otherwise the latest day before it that the rule allows (the
    /// occurrence was postponed in Todoist). After completion, the
    /// due date itself. Null if the rule has ended by then or has no
    /// such day in the year before.
    /// </summary>
    private static DateOnly? StartFor(
        RecurrenceRule rule,
        RecurrenceMode mode,
        DateOnly due)
    {
        if (rule.Until is { } until && until < due)
        {
            return null;
        }

        if (mode == RecurrenceMode.AfterCompletion)
        {
            return due;
        }

        for (var back = 0; back <= 400; back++)
        {
            var day = due.AddDays(-back);
            if (rule.IsOccurrence(day, day))
            {
                return day;
            }
        }

        return null;
    }

    /// <summary>Puts back, in the link, what was last imported for
    /// fields that could not be written.</summary>
    private static void Revert(
        TodoistLink link,
        Dictionary<string, string> last,
        IEnumerable<string> fields)
    {
        var now = Read(link);
        var changed = false;
        foreach (var field in fields)
        {
            if (last.TryGetValue(field, out var value))
            {
                now[field] = value;
            }
            else
            {
                now.Remove(field);
            }

            changed = true;
        }

        if (changed)
        {
            link.Imported = Write(now);
        }
    }

    /// <summary>
    /// Deals with items imported before whose task is no longer
    /// open in Todoist.
    /// </summary>
    private async Task HandleGoneAsync(
        HashSet<string> seen,
        IReadOnlyDictionary<string, TodoistFate> fates,
        CancellationToken cancellationToken)
    {
        var gone = _links.Values
            .Where(l => l.Kind == TodoistKinds.Item
                && !seen.Contains(l.TodoistId))
            .ToList();
        if (gone.Count == 0)
        {
            return;
        }

        var ids = gone.Select(l => l.TargetId).ToList();
        var items = await db.Items
            .Where(item => ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        foreach (var link in gone)
        {
            if (!items.TryGetValue(link.TargetId, out var item)
                || item.IsCompleted)
            {
                continue;
            }

            var last = Read(link);
            var edited = Fields(item)
                .Where(f => last.TryGetValue(f.Key, out var v) && v != f.Value)
                .Select(f => f.Key)
                .ToList();
            var (fate, completedAt) = fates.GetValueOrDefault(link.TodoistId)
                ?? new TodoistFate(TodoistTaskFate.Unknown);
            if (fate is TodoistTaskFate.Unknown or TodoistTaskFate.Open)
            {
                Say("gone", TodoistKinds.Item, link.TodoistId, item.Title,
                    fate == TodoistTaskFate.Open
                        ? "still open in Todoist but not imported"
                            + " (archived project?); left as it is"
                        : "Todoist did not say what became of it; left"
                            + " as it is");
                continue;
            }

            if (edited.Count > 0)
            {
                Say("gone", TodoistKinds.Item, link.TodoistId, item.Title,
                    $"{fate.ToString().ToLowerInvariant()} in Todoist, but"
                    + $" changed here ({string.Join(", ", edited)});"
                    + " left as it is");
                continue;
            }

            if (fate == TodoistTaskFate.Deleted)
            {
                item.Delete(options.Now);
                Say("deleted", TodoistKinds.Item, link.TodoistId,
                    item.Title, "deleted in Todoist");
                continue;
            }

            // The series is over in Todoist, so it is over here too.
            item.StopRepeating();
            item.Complete(completedAt ?? options.Now, options.Zone);
            Say("completed", TodoistKinds.Item, link.TodoistId,
                item.Title, "completed in Todoist");
        }
    }

    /// <summary>
    /// Which fields to bring in from Todoist, and updates the link to
    /// what the import will have written. Reports edits kept.
    /// </summary>
    private HashSet<string> Merge(
        TodoistLink link,
        Dictionary<string, string> incoming,
        Dictionary<string, string> current,
        string what,
        string todoistId,
        string name)
    {
        var last = Read(link);
        var apply = new HashSet<string>();
        var next = new Dictionary<string, string>(last);
        var kept = new List<string>();
        foreach (var (field, value) in incoming)
        {
            var now = current.GetValueOrDefault(field, "");
            if (!last.TryGetValue(field, out var before))
            {
                // Not imported before: bring it in.
                before = now;
            }

            if (value == before || value == now)
            {
                // Todoist has not changed it, or both agree.
                next[field] = value == now ? value : before;
                continue;
            }

            if (now == before)
            {
                apply.Add(field);
                next[field] = value;
                continue;
            }

            kept.Add(field);
        }

        if (kept.Count > 0)
        {
            Say("kept", what, todoistId, name,
                "changed both here and in Todoist; kept Nudge's "
                + string.Join(", ", kept));
        }

        var text = Write(next);
        if (text != link.Imported)
        {
            link.Imported = text;
        }

        return apply;
    }

    private void Updated(
        HashSet<string> apply,
        string what,
        string id,
        string name)
    {
        if (apply.Count > 0)
        {
            Say("updated", what, id, name,
                string.Join(", ", apply.Order(StringComparer.Ordinal)));
        }
    }

    private void AddLink(
        string kind,
        string id,
        Guid target,
        Dictionary<string, string> imported)
    {
        var link = new TodoistLink(kind, id, target, Write(imported));
        db.TodoistLinks.Add(link);
        _links[(kind, id)] = link;
    }

    /// <summary>An item's fields, written as
    /// <see cref="Wanted"/> writes them.</summary>
    private static Dictionary<string, string> Fields(Item item)
    {
        return new Dictionary<string, string>
        {
            ["title"] = item.Title,
            ["notes"] = item.Notes,
            ["state"] = item.State.ToString(),
            ["priority"] = item.Priority.ToString(),
            ["project"] = Id(item.Project?.Id),
            ["contexts"] = Ids(
                item.Contexts.Where(c => !c.IsDeleted).Select(c => c.Id)),
            ["repeat"] = item.Recurrence is { } r
                ? Repeat(r.Rule, r.Mode)
                : "",
            ["due"] = item.DueDate is { } date
                ? Due(date, item.DueTime)
                : "",
            ["reminders"] = string.Join(
                ',',
                item.Reminders
                    .Select(ReminderText)
                    .Distinct()
                    .Order(StringComparer.Ordinal)),
        };
    }

    private static string Id(Guid? id) => id?.ToString("D") ?? "";

    private static string Ids(IEnumerable<Guid> ids) =>
        string.Join(
            ',',
            ids.Select(id => id.ToString("D"))
                .Distinct()
                .Order(StringComparer.Ordinal));

    private static string Due(
        DateOnly date,
        TimeOnly? time)
    {
        var text = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return time is { } t
            ? text + "T" + t.ToString("HH:mm", CultureInfo.InvariantCulture)
            : text;
    }

    private static string Repeat(
        RecurrenceRule rule,
        RecurrenceMode mode) => $"{rule}|{mode}";

    private static (RecurrenceRule Rule, RecurrenceMode Mode) ParseRepeat(
        string text)
    {
        var bar = text.LastIndexOf('|');
        return (
            RecurrenceRule.Parse(text[..bar]),
            Enum.Parse<RecurrenceMode>(text[(bar + 1)..]));
    }

    /// <summary>
    /// A Todoist due date as the owner's local day and time: a plain
    /// day, a floating time (as written), or an instant (in UTC,
    /// ending in Z) moved into the owner's zone. Seconds are
    /// dropped.
    /// </summary>
    private (DateOnly Date, TimeOnly? Time)? ParseDue(string text)
    {
        if (DateOnly.TryParseExact(
                text,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var day))
        {
            return (day, null);
        }

        if (Instant(text) is not { } instant)
        {
            return null;
        }

        var local = TimeZoneInfo.ConvertTime(instant, options.Zone);
        return (
            DateOnly.FromDateTime(local.DateTime),
            new TimeOnly(local.Hour, local.Minute));
    }

    private static readonly string[] DateTimeFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss",
        "yyyy-MM-dd'T'HH:mm",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
    ];

    /// <summary>
    /// A Todoist date-time as an instant: one ending in Z is in UTC;
    /// one without is the owner's wall-clock time (a floating time).
    /// </summary>
    private DateTimeOffset? Instant(string text)
    {
        var utc = text.EndsWith('Z');
        if (!DateTime.TryParseExact(
                utc ? text[..^1] : text,
                DateTimeFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            return null;
        }

        if (utc)
        {
            return new DateTimeOffset(
                DateTime.SpecifyKind(parsed, DateTimeKind.Utc));
        }

        // A wall-clock time that does not exist (the hour skipped
        // when clocks go forward) is taken an hour later.
        var wall = DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified);
        if (options.Zone.IsInvalidTime(wall))
        {
            wall = wall.AddHours(1);
        }

        return new DateTimeOffset(
            wall,
            options.Zone.GetUtcOffset(wall));
    }

    /// <summary>A Todoist reminder as Nudge keeps it, written as text
    /// (<c>rel:-30</c> minutes from the due date, or
    /// <c>abs:2026-12-10T09:00:00Z</c>); null for one Nudge cannot
    /// hold (a location, or a relative one with no due date).
    /// </summary>
    private string? ReminderText(
        TodoistReminder reminder,
        string due)
    {
        switch (reminder.Type)
        {
            case "relative" when reminder.MinuteOffset is { } minutes
                && due.Length > 0
                && TimeSpan.FromMinutes(minutes).Duration()
                    <= Reminder.MaxOffset:
                return "rel:" + (-minutes).ToString(
                    CultureInfo.InvariantCulture);

            case "absolute" when reminder.Due is { } at
                && Instant(at.Date) is { } instant:
                return "abs:" + instant.UtcDateTime.ToString(
                    "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    CultureInfo.InvariantCulture);

            default:
                return null;
        }
    }

    private static string ReminderText(Reminder reminder)
    {
        if (reminder.Offset is { } offset)
        {
            return "rel:" + ((int)offset.TotalMinutes).ToString(
                CultureInfo.InvariantCulture);
        }

        return "abs:" + reminder.At!.Value.UtcDateTime.ToString(
            "yyyy-MM-dd'T'HH:mm:ss'Z'",
            CultureInfo.InvariantCulture);
    }

    private static Reminder ParseReminder(string text)
    {
        if (text.StartsWith("rel:", StringComparison.Ordinal))
        {
            return Reminder.FromDue(TimeSpan.FromMinutes(
                int.Parse(text[4..], CultureInfo.InvariantCulture)));
        }

        return Reminder.AtInstant(DateTimeOffset.ParseExact(
            text[4..],
            "yyyy-MM-dd'T'HH:mm:ss'Z'",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal));
    }

    private static string Comment(TodoistComment comment)
    {
        var text = new StringBuilder("- ");
        if (comment.PostedAt is { Length: >= 10 } posted)
        {
            text.Append(posted[..10]).Append(": ");
        }

        text.Append(comment.Content.Trim());
        if (comment.FileAttachment is { } file)
        {
            text.Append(" [attachment: ").Append(file.FileName);
            if (!string.IsNullOrEmpty(file.FileUrl))
            {
                text.Append(' ').Append(file.FileUrl);
            }

            text.Append(']');
        }

        return comment.Content.Trim().Length == 0
            && comment.FileAttachment is null
            ? ""
            : text.ToString();
    }

    private static string Title(string text) =>
        string.IsNullOrWhiteSpace(text) ? Untitled : text.Trim();

    private static Dictionary<string, string> Read(TodoistLink link) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(link.Imported)
            ?? [];

    private static string Write(Dictionary<string, string> fields) =>
        JsonSerializer.Serialize(
            new SortedDictionary<string, string>(
                fields,
                StringComparer.Ordinal));

    private void Say(
        string kind,
        string what,
        string id,
        string name,
        string detail)
    {
        _report.Add(new TodoistReportLine(kind, what, id, name, detail));
    }

    private sealed record Wanted(
        Dictionary<string, string> Fields,
        Project? Project);
}
