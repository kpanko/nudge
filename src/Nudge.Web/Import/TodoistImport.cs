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

    /// <summary>A finished item made by the history import for a
    /// task no longer in Todoist (or, for a lost id, for a title):
    /// kept apart from <see cref="Item"/> so the state import never
    /// asks Todoist about it.</summary>
    public const string History = "history";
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
    /// <summary>
    /// The Todoist label (case ignored) that told planning-agent's
    /// nightly replan to leave a task alone. It is not made a
    /// context: a task that has it becomes an item with
    /// <see cref="Item.DoNotAutoReschedule"/>, the field that does
    /// the same job in Nudge.
    /// </summary>
    public const string NoRescheduleLabel = "no_reschedule";

    private const string Untitled = "(untitled)";

    /// <summary>
    /// What the import wrote, for fields added after a link was made:
    /// the value every item had then, so that a later edit in Nudge
    /// is still seen as one.
    /// </summary>
    private static readonly Dictionary<string, string> Defaults = new()
    {
        ["noreschedule"] = "false",
        ["duration"] = "",
        ["deadline"] = "",
    };

    /// <summary>The line imports before Nudge had deadlines put in
    /// an item's notes, followed by the date.</summary>
    private const string OldDeadlineLine = "Deadline in Todoist: ";

    private readonly List<TodoistReportLine> _report = [];
    private readonly Dictionary<(string Kind, string Id), TodoistLink>
        _links = [];
    private readonly Dictionary<Guid, Project> _projects = [];
    private readonly Dictionary<Guid, Context> _contexts = [];

    // Todoist project or section (kind and id; Todoist ids are not
    // unique across kinds) to the Nudge project it became; null
    // where its items have no project (it was deleted in Nudge).
    private readonly Dictionary<(string Kind, string Id), Project?>
        _projectFor = [];

    // Todoist names (projects, sections) for placing items on lists.
    private readonly Dictionary<(string Kind, string Id), string>
        _todoistNames = [];

    // Label name, lower case, to its context; null where the
    // context was deleted in Nudge.
    private readonly Dictionary<string, Context?> _contextFor = [];

    // Contexts a label has taken in this run.
    private readonly HashSet<Guid> _claimed = [];

    private bool _ran;

    public IReadOnlyList<TodoistReportLine> Report => _report;

    /// <summary>
    /// The tasks imported before that are not among the open tasks of
    /// <paramref name="snapshot"/>, each with the item it is linked
    /// to: the ones to ask Todoist about, before
    /// <see cref="RunAsync"/>, so that no transaction is held open
    /// while Todoist answers.
    /// </summary>
    public static async Task<Dictionary<string, Guid>> GoneTasksAsync(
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
            .Select(link => new { link.TodoistId, link.TargetId })
            .ToListAsync(cancellationToken);
        return linked
            .Where(link => !open.Contains(link.TodoistId))
            .ToDictionary(link => link.TodoistId, link => link.TargetId);
    }

    /// <summary>
    /// Makes the changes in the context, without saving them, from a
    /// snapshot and the fates of gone tasks, both read from Todoist
    /// beforehand. An instance runs once.
    /// </summary>
    /// <param name="asked">What <see cref="GoneTasksAsync"/> found:
    /// a fate is used only for a task still linked to the same item,
    /// since the links may have changed while Todoist was asked.
    /// </param>
    /// <param name="fates">What became of the tasks in
    /// <paramref name="asked"/>; a task missing from it counts as
    /// unknown.</param>
    /// <exception cref="InvalidOperationException">The instance has
    /// run before.</exception>
    public async Task RunAsync(
        TodoistSnapshot snapshot,
        IReadOnlyDictionary<string, Guid> asked,
        IReadOnlyDictionary<string, TodoistFate> fates,
        CancellationToken cancellationToken)
    {
        if (_ran)
        {
            throw new InvalidOperationException(
                "An import runs once; make a new one to run again.");
        }

        _ran = true;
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
        await HandleGoneAsync(seen, asked, fates, cancellationToken);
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
                parent = _projectFor.GetValueOrDefault(
                    (TodoistKinds.Project, parentId));
            }

            done.Add(project.Id);
            var key = (TodoistKinds.Project, project.Id);
            _todoistNames[key] = project.Name;
            _projectFor[key] = ImportProject(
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

            if (!_projectFor.TryGetValue(
                    (TodoistKinds.Project, section.ProjectId),
                    out var parent))
            {
                Say("skipped", TodoistKinds.Section, section.Id,
                    section.Name, "its project was not imported");
                continue;
            }

            var key = (TodoistKinds.Section, section.Id);
            _todoistNames[key] = section.Name;
            _projectFor[key] = parent is null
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

    /// <summary>
    /// Labels in Todoist's list are linked by their id, so one renamed
    /// there renames its context here; a name found only on tasks (a
    /// label shared by someone else) is linked by the name, with
    /// <see cref="ByName"/> in front.
    /// </summary>
    private void ImportLabels(TodoistSnapshot snapshot)
    {
        // Labels linked before go first, so that a label renamed in
        // Todoist has renamed its context before a new label looks
        // for a context of the old name.
        var listed = snapshot.Labels
            .Where(label => !label.IsDeleted
                && !string.IsNullOrWhiteSpace(label.Name)
                && !IsNoReschedule(label.Name))
            .Select(label => (label.Id, Name: label.Name.Trim()))
            .DistinctBy(label => label.Name.ToLowerInvariant())
            .OrderBy(label => _links.ContainsKey(
                (TodoistKinds.Label, label.Id)) ? 0 : 1)
            .ToList();
        var listedIds = listed.Select(label => label.Id).ToHashSet();
        var listedNames = listed
            .Select(label => label.Name.ToLowerInvariant())
            .ToHashSet();
        var onTasksOnly = snapshot.Items
            .Where(task => !task.Checked && !task.IsDeleted)
            .SelectMany(task => task.Labels)
            .Where(name => !string.IsNullOrWhiteSpace(name)
                && !IsNoReschedule(name))
            .Select(name => name.Trim())
            .Where(name => !listedNames.Contains(name.ToLowerInvariant()))
            .DistinctBy(name => name.ToLowerInvariant())
            .Select(name => (Id: TaskLabelId(name, listedIds), Name: name))
            .ToList();
        foreach (var (id, name) in listed.Concat(onTasksOnly))
        {
            ImportLabel(id, name);
        }

        // One note, whether the label is in the owner's list or only
        // on tasks (a label shared by someone else).
        var noReschedule = snapshot.Labels
            .Where(label => !label.IsDeleted && IsNoReschedule(label.Name))
            .Select(label => (label.Id, Name: label.Name.Trim()))
            .Concat(snapshot.Items
                .Where(task => !task.Checked && !task.IsDeleted)
                .SelectMany(task => task.Labels)
                .Where(IsNoReschedule)
                .Select(name => (Id: ByName + NoRescheduleLabel,
                    Name: name.Trim())))
            .FirstOrDefault();
        if (noReschedule.Name is not null)
        {
            Say("note", TodoistKinds.Label, noReschedule.Id,
                noReschedule.Name,
                "not a context; its tasks are marked do not"
                + " auto-reschedule");
        }
    }

    private static bool IsNoReschedule(string name) =>
        string.Equals(
            name.Trim(),
            NoRescheduleLabel,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The link id for a label name seen only on tasks: that of a
    /// label linked before under this name that has left Todoist's
    /// list (deleted there, but still on tasks), so that its context
    /// is kept, or left alone if it was deleted in Nudge; otherwise
    /// the name itself.
    /// </summary>
    private string TaskLabelId(
        string name,
        HashSet<string> listedIds)
    {
        var key = name.ToLowerInvariant();
        if (_links.ContainsKey((TodoistKinds.Label, ByName + key)))
        {
            return ByName + key;
        }

        var former = _links.Values.FirstOrDefault(
            link => link.Kind == TodoistKinds.Label
                && !link.TodoistId.StartsWith(ByName, StringComparison.Ordinal)
                && !listedIds.Contains(link.TodoistId)
                && Read(link).GetValueOrDefault("name") == key);
        return former?.TodoistId ?? ByName + key;
    }

    /// <summary>Put before a label's name where it is linked by
    /// name; no Todoist id has a colon.</summary>
    private const string ByName = "name:";

    private void ImportLabel(
        string id,
        string name)
    {
        // Names are compared without case, as contexts are: a context
        // taken over keeps its Nudge spelling, and a label renamed
        // only in case changes nothing.
        var key = name.ToLowerInvariant();
        var incoming = new Dictionary<string, string> { ["name"] = key };
        if (_links.TryGetValue((TodoistKinds.Label, id), out var link))
        {
            if (!_contexts.TryGetValue(link.TargetId, out var linked)
                || linked.IsDeleted)
            {
                _contextFor[key] = null;
                Say("left", TodoistKinds.Label, id, name,
                    "deleted in Nudge; not given to items");
                return;
            }

            var last = Read(link);
            var apply = Merge(
                link,
                incoming,
                new Dictionary<string, string>
                {
                    ["name"] = linked.Name.ToLowerInvariant(),
                },
                TodoistKinds.Label,
                id,
                name);
            if (apply.Contains("name"))
            {
                if (_contexts.Values.Any(c => c != linked
                        && !c.IsDeleted
                        && string.Equals(
                            c.Name,
                            name,
                            StringComparison.OrdinalIgnoreCase)))
                {
                    apply.Remove("name");
                    Revert(link, last, ["name"]);
                    Say("kept", TodoistKinds.Label, id, name,
                        "not renamed: another context has that name");
                }
                else
                {
                    linked.Name = name;
                }
            }

            Updated(apply, TodoistKinds.Label, id, name);
            _contextFor[key] = linked;
            _claimed.Add(linked.Id);
            return;
        }

        var existing = _contexts.Values.FirstOrDefault(
            c => !c.IsDeleted
                && string.Equals(
                    c.Name,
                    name,
                    StringComparison.OrdinalIgnoreCase));
        if (existing is not null && _claimed.Contains(existing.Id))
        {
            // Another label holds that context (its rename here was
            // refused), and contexts cannot share a name. Not linked,
            // so it is tried again next time.
            _contextFor[key] = null;
            Say("left", TodoistKinds.Label, id, name,
                "a context of that name belongs to another label; not"
                + " given to items");
            return;
        }

        var context = existing ?? new Context(name);
        if (existing is null)
        {
            db.Contexts.Add(context);
            _contexts[context.Id] = context;
            Say("created", TodoistKinds.Label, id, name, "a context");
        }
        else
        {
            Say("linked", TodoistKinds.Label, id, name,
                "a context of that name already existed");
        }

        _contextFor[key] = context;
        _claimed.Add(context.Id);
        AddLink(TodoistKinds.Label, id, context.Id, incoming);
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
                if (!apply.Contains("notes")
                    && DropOldDeadline(
                        linked,
                        link,
                        last,
                        wanted.Fields))
                {
                    apply.Add("notes");
                }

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

    /// <summary>
    /// Takes out of an item's notes the deadline line an import made
    /// before Nudge had deadlines, where the notes were edited here
    /// since, so that the import did not replace them. Only that
    /// paragraph goes, and only when it can be told for the import's:
    /// on a link made before Nudge had deadlines
    /// (<paramref name="before"/>, the link's record before this
    /// import, has no deadline), and exactly the line for the deadline
    /// Todoist gives now, which the item's field takes. Not while the
    /// import still writes it (a deadline it cannot read). A paragraph
    /// that only begins the same way may be Todoist's own description
    /// and is kept. It goes from the link's record of the notes too,
    /// so that the next import does not see Todoist's notes as
    /// changed.
    /// </summary>
    /// <returns>Whether the item's notes were changed.</returns>
    private static bool DropOldDeadline(
        Item item,
        TodoistLink link,
        Dictionary<string, string> before,
        Dictionary<string, string> wanted)
    {
        // Only the line for the deadline the item now gets: a
        // paragraph that merely begins the same way may be the task's
        // own description, and is left alone.
        if (before.ContainsKey("deadline")
            || wanted["deadline"] is not { Length: > 0 } deadline)
        {
            return false;
        }

        var last = Read(link);
        if (!last.TryGetValue("notes", out var written))
        {
            return false;
        }

        var line = OldDeadlineLine + deadline;
        if (!Paragraphs(written).Contains(line)
            || Paragraphs(wanted["notes"]).Contains(line))
        {
            return false;
        }

        last["notes"] = Without(written, line);
        link.Imported = Write(last);
        if (!Paragraphs(item.Notes).Contains(line))
        {
            return false;
        }

        item.Notes = Without(item.Notes, line);
        return true;

        static List<string> Paragraphs(string text) =>
            [.. text.Split("\n\n")];

        static string Without(
            string text,
            string paragraph)
        {
            var parts = Paragraphs(text);
            parts.Remove(paragraph);
            return string.Join("\n\n", parts);
        }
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
            var place = task.SectionId is { } section
                && _projectFor.ContainsKey((TodoistKinds.Section, section))
                    ? (TodoistKinds.Section, section)
                    : (TodoistKinds.Project, task.ProjectId);
            if (!_projectFor.TryGetValue(place, out project))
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

        var deadlineDate = "";
        if (task.Deadline is { Date.Length: > 0 } deadline)
        {
            if (DateOnly.TryParseExact(
                    deadline.Date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var day))
            {
                deadlineDate = Day(day);
            }
            else
            {
                notes.Add(OldDeadlineLine + deadline.Date);
                Say("note", TodoistKinds.Item, task.Id, title,
                    $"its deadline '{deadline.Date}' was not understood;"
                    + " it is in the notes");
            }
        }

        var duration = "";
        if (task.Duration is { Amount: > 0 } length)
        {
            var minutes = length.Unit switch
            {
                "minute" => (long)length.Amount,
                "day" => (long)length.Amount * 24 * 60,
                _ => (long?)null,
            };
            if (minutes is >= 1 and <= Item.MaxDurationMinutes)
            {
                duration = minutes.Value.ToString(
                    CultureInfo.InvariantCulture);
                if (length.Unit == "day")
                {
                    Say("note", TodoistKinds.Item, task.Id, title,
                        $"its duration of {length.Amount} day(s) became"
                        + $" {duration} minutes");
                }
            }
            else
            {
                Say("note", TodoistKinds.Item, task.Id, title,
                    $"its duration ({length.Amount} {length.Unit}) was"
                    + " left out: Nudge keeps 1 minute to a week");
            }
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
            ["noreschedule"] = Flag(task.Labels.Any(IsNoReschedule)),
            ["duration"] = duration,
            ["deadline"] = deadlineDate,
            ["repeat"] = repeat,
            ["due"] = due,
            ["reminders"] = string.Join(
                ',',
                reminderTexts.Distinct().Order(StringComparer.Ordinal)),
        };
        return new Wanted(fields, project);
    }

    /// <summary>Where the item goes: a list named by the options
    /// first (a label on a task in Todoist's inbox counts too), then
    /// the inbox, then Next actions.</summary>
    private ItemState State(
        TodoistTask task,
        bool inInbox)
    {
        var names = new List<string>(task.Labels);
        if (_todoistNames.TryGetValue(
                (TodoistKinds.Project, task.ProjectId),
                out var projectName))
        {
            names.Add(projectName);
        }

        if (task.SectionId is { } section
            && _todoistNames.TryGetValue(
                (TodoistKinds.Section, section),
                out var sectionName))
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

        if (Named(options.Someday))
        {
            return ItemState.Someday;
        }

        return inInbox ? ItemState.Inbox : ItemState.NextAction;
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

        if (apply.Contains("noreschedule"))
        {
            item.DoNotAutoReschedule = fields["noreschedule"] == Flag(true);
        }

        if (apply.Contains("duration"))
        {
            item.Duration = fields["duration"] is { Length: > 0 } minutes
                ? int.Parse(minutes, CultureInfo.InvariantCulture)
                : null;
        }

        if (apply.Contains("deadline"))
        {
            item.Deadline = fields["deadline"] is { Length: > 0 } day
                ? DateOnly.ParseExact(
                    day,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture)
                : null;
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
            else if (wantDue is not null
                && !apply.Contains("due")
                && dueDate is null)
            {
                // A repeating item needs a due date, and the owner
                // cleared this one here: their edit wins, and the rule
                // is offered again next time.
                failed.Add("repeat");
                Say("kept", TodoistKinds.Item, taskId, title,
                    "the due date was cleared in Nudge; the repeat rule"
                    + " from Todoist was not added");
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
                Say("kept", TodoistKinds.Item, taskId, title,
                    "Todoist has no due date, but the item still repeats"
                    + " here and must have one; due date not changed");
            }
        }

        // A reminder relative to the due date needs one on the item
        // as it now stands, which may be a date kept from Nudge.
        if (apply.Contains("reminders")
            && item.DueDate is null
            && fields["reminders"].Split(',').Any(
                r => r.StartsWith("rel:", StringComparison.Ordinal)))
        {
            failed.Add("reminders");
            Say("kept", TodoistKinds.Item, taskId, title,
                "a reminder from Todoist is relative to the due date, but"
                + " the item has none here; reminders not changed");
        }
        else if (apply.Contains("reminders"))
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
        IReadOnlyDictionary<string, Guid> asked,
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
                .Where(f => LastWrote(last, f.Key, out var v) && v != f.Value)
                .Select(f => f.Key)
                .ToList();
            if (!asked.TryGetValue(link.TodoistId, out var askedFor)
                || askedFor != link.TargetId)
            {
                // Linked anew (an undone import, then another) after
                // Todoist was asked: what it said was about the old
                // item.
                Say("gone", TodoistKinds.Item, link.TodoistId, item.Title,
                    "imported again while Todoist was being asked; left"
                    + " as it is");
                continue;
            }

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
            if (!LastWrote(last, field, out var before))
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
    /// <see cref="Wanted"/> writes them; and its defer date, which
    /// Todoist has no field for: it is recorded when the item is made
    /// and never brought in, so that a defer date set here counts as
    /// an edit when the task goes from Todoist.</summary>
    private static Dictionary<string, string> Fields(Item item)
    {
        return new Dictionary<string, string>
        {
            ["defer"] = item.DeferUntil?.ToString(
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture) ?? "",
            ["title"] = item.Title,
            ["notes"] = item.Notes,
            ["state"] = item.State.ToString(),
            ["priority"] = item.Priority.ToString(),
            ["project"] = Id(item.Project?.Id),
            ["contexts"] = Ids(
                item.Contexts.Where(c => !c.IsDeleted).Select(c => c.Id)),
            ["noreschedule"] = Flag(item.DoNotAutoReschedule),
            ["duration"] = item.Duration?.ToString(
                CultureInfo.InvariantCulture) ?? "",
            ["deadline"] = item.Deadline is { } deadline
                ? Day(deadline)
                : "",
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

    private static string Flag(bool value) => value ? "true" : "false";

    /// <summary>What the import last wrote to a field, if it is
    /// known.</summary>
    private static bool LastWrote(
        Dictionary<string, string> last,
        string field,
        out string value)
    {
        if (last.TryGetValue(field, out var written)
            || Defaults.TryGetValue(field, out written))
        {
            value = written;
            return true;
        }

        value = "";
        return false;
    }

    private static string Day(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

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
        // Todoist's times are whole minutes; a time set here may not
        // be, and keeps its seconds so that the edit shows.
        var text = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return time is { } t
            ? text + "T" + t.ToString(
                t.Second == 0 && t.Ticks % TimeSpan.TicksPerSecond == 0
                    ? "HH:mm"
                    : "HH:mm:ss.FFFFFFF",
                CultureInfo.InvariantCulture)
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
