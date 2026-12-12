using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Nudge.Core;
using Nudge.Web.Data;

namespace Nudge.Web.Import;

/// <summary>How the history import places things.</summary>
/// <param name="Zone">The owner's time zone, for due dates given as
/// an instant and for what day a completion fell on.</param>
/// <param name="OpenRepeating">Set when the completions come from the
/// live account's activity log rather than an export: the ids of the
/// tasks open and repeating in Todoist now. A completion of any
/// other linked task is then not recorded: that task was finished in
/// Todoist, and completing its item (by the state import, or the
/// owner) records it. And no id is taken as lost.</param>
public sealed record TodoistHistoryOptions(
    TimeZoneInfo Zone,
    IReadOnlySet<string>? OpenRepeating = null);

/// <summary>What the history import found and did, in numbers; the
/// only part of it that may go to a log.</summary>
public sealed record TodoistHistoryCounts
{
    /// <summary>Completion events in the activity log.</summary>
    public int Events { get; init; }

    /// <summary>Completions taken back by an <c>uncompleted</c>
    /// event.</summary>
    public int Undone { get; init; }

    /// <summary>Completions dropped as a repeat of the one before,
    /// within a minute.</summary>
    public int Collapsed { get; init; }

    /// <summary>Completions read from a completed task with no event
    /// near its completion date.</summary>
    public int FromTasks { get; init; }

    /// <summary>Completions Nudge already had.</summary>
    public int AlreadyThere { get; init; }

    /// <summary>Completions added.</summary>
    public int Recorded { get; init; }

    /// <summary>From the live account only: completions not recorded
    /// because their task is no longer open and repeating in Todoist,
    /// so completing its item records the one that finished it.
    /// </summary>
    public int OfFinishedTasks { get; init; }

    /// <summary>Finished items made for tasks no longer in Todoist.
    /// </summary>
    public int ItemsCreated { get; init; }
}

/// <summary>
/// Brings the completions in a Todoist export into Nudge's
/// completion history: those of tasks imported before (by
/// <see cref="TodoistImport"/>) go on their items; those of tasks no
/// longer in Todoist go on finished items made for them. Run again,
/// it adds nothing.
/// </summary>
/// <remarks>
/// <para>
/// The activity log's <c>completed</c> events are the source. One
/// taken back by an <c>uncompleted</c> event is dropped, and so is a
/// completion within a minute of the one before (Todoist sometimes
/// logs one twice), unless the two are of different occurrences. A
/// completed task with no event within a day of its completion date
/// gets one completion at that date.
/// </para>
/// <para>
/// Old events may carry one number in place of the task's id for
/// many tasks (an id Todoist could not carry over to its new ids).
/// Those are told apart by title.
/// </para>
/// <para>
/// A completion within a minute of one the item already has is
/// taken to be that one, so a second run, or a completion the state
/// import made for a task completed in Todoist, is not recorded
/// twice.
/// </para>
/// <para>
/// The same runs on the live account's activity log, for completions
/// made since the export (<see cref="TodoistHistoryOptions.OpenRepeating"/>),
/// in the same context as a state import not yet saved: what that
/// import has added (links, items, completions, projects) counts as
/// if it were saved.
/// </para>
/// <para>
/// It only changes the context; the caller sets
/// <see cref="NudgeDbContext.Source"/>, holds the transaction, and
/// saves (or, for a dry run, does not). Everything lands in one
/// change, which one undo takes back, links included.
/// </para>
/// </remarks>
public sealed class TodoistHistory(
    NudgeDbContext db,
    TodoistHistoryOptions options)
{
    /// <summary>Two completions closer than this are one.</summary>
    public static readonly TimeSpan SameCompletion = TimeSpan.FromMinutes(1);

    /// <summary>In front of the lower-case title that stands in for
    /// a lost task id in a <see cref="TodoistKinds.History"/> link.
    /// </summary>
    public const string ByTitle = "title:";

    private const string Untitled = "(untitled)";

    private static readonly TimeSpan NearEvent = TimeSpan.FromDays(1);

    private readonly List<TodoistReportLine> _report = [];

    private bool _ran;

    public IReadOnlyList<TodoistReportLine> Report => _report;

    public TodoistHistoryCounts Counts { get; private set; } = new();

    /// <summary>
    /// Whether the state import has been applied: without its links,
    /// the completions of open tasks would have no item to go on.
    /// </summary>
    public static Task<bool> StateImportedAsync(
        NudgeDbContext db,
        CancellationToken cancellationToken) =>
        db.TodoistLinks.AnyAsync(
            link => link.Kind == TodoistKinds.Item,
            cancellationToken);

    /// <summary>
    /// Makes the changes in the context, without saving them. An
    /// instance runs once.
    /// </summary>
    /// <exception cref="InvalidOperationException">The instance has
    /// run before.</exception>
    public async Task RunAsync(
        TodoistExport export,
        CancellationToken cancellationToken)
    {
        if (_ran)
        {
            throw new InvalidOperationException(
                "An import runs once; make a new one to run again.");
        }

        _ran = true;
        var tasks = new Dictionary<string, TodoistExportItem>();
        foreach (var task in export.Items.Where(
                     t => !string.IsNullOrEmpty(t.Id)))
        {
            tasks[task.Id] = task;
        }

        var (done, counts) = Completions(export, tasks);

        // Read into the context, so that what a state import in the
        // same context added and has not saved is found too, and what
        // it removed is not.
        db.ChangeTracker.DetectChanges();
        await db.TodoistLinks.LoadAsync(cancellationToken);
        var links = db.TodoistLinks.Local
            .ToDictionary(link => (link.Kind, link.TodoistId));
        var targets = new Dictionary<string, TodoistLink>();

        // A task with a finished item from before and an item now
        // (reopened in Todoist): what the finished one holds counts.
        var before = new Dictionary<string, Guid>();
        foreach (var key in done.Keys)
        {
            links.TryGetValue((TodoistKinds.History, key), out var history);
            if (!key.StartsWith(ByTitle, StringComparison.Ordinal)
                && links.TryGetValue((TodoistKinds.Item, key), out var link))
            {
                targets[key] = link;
                if (history is not null)
                {
                    before[key] = history.TargetId;
                }
            }
            else if (history is not null)
            {
                targets[key] = history;
            }
        }

        var ids = targets.Values
            .Select(link => link.TargetId)
            .Concat(before.Values)
            .ToHashSet();
        var items = db.Items.Local
            .Where(item => ids.Contains(item.Id))
            .ToDictionary(item => item.Id);
        var unread = ids.Where(id => !items.ContainsKey(id)).ToList();
        foreach (var item in await db.Items
                     .IgnoreQueryFilters()
                     .Where(item => unread.Contains(item.Id))
                     .ToListAsync(cancellationToken))
        {
            items[item.Id] = item;
        }

        var stored = await db.Completions
            .AsNoTracking()
            .Where(c => ids.Contains(c.ItemId))
            .Select(c => new
            {
                c.ItemId,
                c.CompletedAt,
                c.OccurrenceDate,
                c.DueDate,
            })
            .ToListAsync(cancellationToken);
        var had = stored
            .Select(c => (c.ItemId, c.CompletedAt, c.OccurrenceDate, c.DueDate))
            .Concat(db.ChangeTracker.Entries<Completion>()
                .Where(entry => entry.State == EntityState.Added
                    && ids.Contains(entry.Entity.ItemId))
                .Select(entry => (
                    entry.Entity.ItemId,
                    entry.Entity.CompletedAt,
                    entry.Entity.OccurrenceDate,
                    entry.Entity.DueDate)))
            .ToLookup(
                c => c.ItemId,
                c => (c.CompletedAt, c.OccurrenceDate, c.DueDate));
        await db.Projects.IgnoreQueryFilters().LoadAsync(cancellationToken);
        var projects = db.Projects.Local
            .ToDictionary(project => project.Id);

        int alreadyThere = 0, recorded = 0, created = 0, left = 0;
        foreach (var (key, list) in done.OrderBy(
                     pair => pair.Key,
                     StringComparer.Ordinal))
        {
            tasks.TryGetValue(key, out var task);
            var title = Title(task?.Content ?? list[^1].Title ?? "");
            if (targets.TryGetValue(key, out var link))
            {
                if (!items.TryGetValue(link.TargetId, out var item))
                {
                    Say("skipped", link.Kind, key, title,
                        $"its item is gone from Nudge; {Count(list.Count)}"
                        + " not recorded");
                    continue;
                }

                // From the live account, a task no longer open and
                // repeating in Todoist has been finished there: the
                // state import records that completion when it
                // completes the item, and the owner's own completion
                // stands for it if it does not. So nothing more is
                // recorded on its item, or it would count twice.
                var finished = options.OpenRepeating is { } repeating
                    && link.Kind == TodoistKinds.Item
                    && !repeating.Contains(key);
                var brought = link.Kind == TodoistKinds.History
                    && task is not null
                        ? FromExport(item, task, links, projects, list)
                        : [];
                var times = had[item.Id]
                    .Concat(before.TryGetValue(key, out var earlier)
                        ? had[earlier]
                        : [])
                    .ToList();
                var added = 0;
                var kept = 0;
                foreach (var completion in list)
                {
                    if (times.Any(t => Same(t, completion)))
                    {
                        alreadyThere++;
                        continue;
                    }

                    if (finished)
                    {
                        kept++;
                        continue;
                    }

                    item.RecordPastCompletion(
                        completion.At,
                        completion.Occurrence,
                        completion.Due);
                    times.Add((
                        completion.At,
                        completion.Occurrence,
                        completion.Due));
                    added++;
                }

                recorded += added;
                left += kept;
                if (kept > 0)
                {
                    Say("skipped", link.Kind, key, item.Title,
                        "not open and repeating in Todoist now; "
                        + $"{Count(kept)} not recorded, as completing"
                        + " the item records it"
                        + (item.IsCompleted ? "" : " (still open here)"));
                    continue;
                }

                Say(added > 0 ? "recorded"
                        : brought.Count > 0 ? "updated"
                        : "unchanged",
                    link.Kind,
                    key,
                    item.Title,
                    (added == list.Count
                        ? Count(added)
                        : $"{Count(added)}; {list.Count - added} already"
                            + " there")
                    + (brought.Count > 0
                        ? $"; {string.Join(" and ", brought)} from the"
                            + " export"
                        : ""));
                continue;
            }

            var made = Finished(
                title,
                task,
                list,
                ProjectFor(links, projects, task, list[^1].ProjectId));
            db.Items.Add(made);
            db.TodoistLinks.Add(new TodoistLink(
                TodoistKinds.History,
                key,
                made.Id,
                "{}"));
            created++;
            recorded += list.Count;
            Say("created", TodoistKinds.History, key, made.Title,
                (task is { IsCompleted: false, IsDeleted: false }
                    ? "open in the export but not in Nudge; "
                    : "")
                + $"a finished item, {Count(list.Count)}");
        }

        Counts = counts with
        {
            AlreadyThere = alreadyThere,
            Recorded = recorded,
            ItemsCreated = created,
            OfFinishedTasks = left,
        };
    }

    /// <summary>
    /// The completions to bring in, by task id (or
    /// <see cref="ByTitle"/> and title, for a lost id), each list in
    /// time order and never empty.
    /// </summary>
    private (Dictionary<string, List<Done>> Done, TodoistHistoryCounts)
        Completions(
            TodoistExport export,
            Dictionary<string, TodoistExportItem> tasks)
    {
        var events = export.Activities
            .Where(a => a.ObjectType == "item"
                && a.EventType is "completed" or "uncompleted")
            .Select(a => (Activity: a, At: Instant(a.EventDate)))
            .ToList();
        foreach (var (activity, _) in events.Where(e => e.At is null))
        {
            Say("skipped", "event", activity.ObjectId ?? "",
                Title(activity.Content ?? ""),
                $"its date could not be read: {activity.EventDate}");
        }

        int undone = 0, collapsed = 0, fromTasks = 0;
        var done = new Dictionary<string, List<Done>>();
        foreach (var group in events
                     .Where(e => e.At is not null)
                     .GroupBy(e => Key(e.Activity)))
        {
            var kept = new List<Done>();
            Done? last = null;
            foreach (var (activity, at) in group
                         .OrderBy(e => e.At)
                         .ThenBy(e => e.Activity.Order.Length)
                         .ThenBy(
                             e => e.Activity.Order.Digits,
                             StringComparer.Ordinal))
            {
                if (activity.EventType == "uncompleted")
                {
                    if (kept.Count > 0)
                    {
                        kept.RemoveAt(kept.Count - 1);
                        undone++;
                    }

                    // A repeat is compared with what still stands.
                    last = kept.Count > 0 ? kept[^1] : null;
                    continue;
                }

                var completion = DoneFrom(activity, at!.Value, tasks);
                if (last is not null
                    && Same((last.At, last.Occurrence, last.Due), completion))
                {
                    collapsed++;
                    continue;
                }

                kept.Add(completion);
                last = completion;
            }

            if (kept.Count > 0)
            {
                done[group.Key] = kept;
            }
        }

        foreach (var task in tasks.Values.Where(t => t.IsCompleted))
        {
            if (IsLost(task.Id))
            {
                continue;
            }

            done.TryGetValue(task.Id, out var kept);
            if (task.DateCompleted is null)
            {
                if (kept is null)
                {
                    Say("skipped", TodoistKinds.Item, task.Id,
                        Title(task.Content),
                        "completed, but with no date and no event");
                }

                continue;
            }

            if (Instant(task.DateCompleted) is not { } at)
            {
                Say("skipped", TodoistKinds.Item, task.Id,
                    Title(task.Content),
                    $"its completion date could not be read:"
                    + $" {task.DateCompleted}");
                continue;
            }

            if (kept?.Any(k => (k.At - at).Duration() < NearEvent) == true)
            {
                continue;
            }

            var due = Day(task.Due?.Date);
            var completion = new Done(
                at,
                task.Due?.IsRecurring == true ? due : null,
                due,
                task.Content,
                task.ProjectId);
            if (kept is null)
            {
                done[task.Id] = [completion];
            }
            else
            {
                kept.Add(completion);
                kept.Sort((x, y) => x.At.CompareTo(y.At));
            }

            fromTasks++;
        }

        return (done, new TodoistHistoryCounts
        {
            Events = events.Count(e => e.At is not null
                && e.Activity.EventType == "completed"),
            Undone = undone,
            Collapsed = collapsed,
            FromTasks = fromTasks,
        });
    }

    private Done DoneFrom(
        TodoistActivity activity,
        DateTimeOffset at,
        Dictionary<string, TodoistExportItem> tasks)
    {
        // The completed occurrence's own due date, on recent events.
        // Older ones may hold the task's due date instead, which for
        // a repeating task may be the next occurrence's; and they do
        // not say whether it repeated. So it is used only for a task
        // the export shows with a due date that does not repeat.
        var once = !activity.IsRecurring
            && activity.ObjectId is { } id
            && tasks.TryGetValue(id, out var task)
            && task.Due is { IsRecurring: false };
        var due = activity.CompletedDueDateLocal is { } local
            ? Day(local)
            : once
                ? Day(activity.DueDate)
                : null;
        return new Done(
            at,
            activity.IsRecurring ? due : null,
            due,
            activity.Content,
            activity.ParentProjectId);
    }

    /// <summary>
    /// A finished item for a task no longer in Todoist, holding its
    /// completions: the last one finishes it, with the due date it
    /// had; the others are recorded as they were.
    /// </summary>
    private Item Finished(
        string title,
        TodoistExportItem? task,
        List<Done> list,
        Project? project)
    {
        var item = new Item(title)
        {
            State = ItemState.NextAction,
            Notes = task?.Description?.Trim() ?? "",
            Project = project,
        };
        foreach (var completion in list.Take(list.Count - 1))
        {
            item.RecordPastCompletion(
                completion.At,
                completion.Occurrence,
                completion.Due);
        }

        var last = list[^1];
        if (last.Due is { } due)
        {
            item.SetDue(due);
        }

        item.Complete(last.At, options.Zone);
        return item;
    }

    /// <summary>
    /// Fills in a finished item made from the activity log, which
    /// knows only the title and project, with what the export says of
    /// its task: the description, if the notes are still empty, and
    /// the section, if the item is still in the section's project.
    /// </summary>
    /// <returns>What was filled in.</returns>
    private static List<string> FromExport(
        Item item,
        TodoistExportItem task,
        Dictionary<(string Kind, string Id), TodoistLink> links,
        Dictionary<Guid, Project> projects,
        List<Done> list)
    {
        var brought = new List<string>();
        if (item.Notes.Length == 0
            && !string.IsNullOrWhiteSpace(task.Description))
        {
            item.Notes = task.Description.Trim();
            brought.Add("notes");
        }

        var wanted = ProjectFor(links, projects, task, list[^1].ProjectId);
        var plain = ProjectFor(
            links,
            projects,
            null,
            task.ProjectId ?? list[^1].ProjectId);
        if (wanted is not null
            && item.Project != wanted
            && (item.Project is null || item.Project == plain))
        {
            item.Project = wanted;
            brought.Add("project");
        }

        return brought;
    }

    /// <summary>The Nudge project for a task's section or project,
    /// if the state import linked one and it is not deleted.</summary>
    private static Project? ProjectFor(
        Dictionary<(string Kind, string Id), TodoistLink> links,
        Dictionary<Guid, Project> projects,
        TodoistExportItem? task,
        string? projectId)
    {
        foreach (var (kind, id) in new[]
                 {
                     (TodoistKinds.Section, task?.SectionId),
                     (TodoistKinds.Project, task?.ProjectId ?? projectId),
                 })
        {
            if (id is not null
                && links.TryGetValue((kind, id), out var link)
                && projects.TryGetValue(link.TargetId, out var project)
                && !project.IsDeleted)
            {
                return project;
            }
        }

        return null;
    }

    /// <summary>The task's id, or for a lost id the title it had.
    /// </summary>
    private string Key(TodoistActivity activity) =>
        activity.ObjectId is { } id && !IsLost(id)
            ? id
            : ByTitle + Title(activity.Content ?? "").ToLowerInvariant();

    /// <summary>Todoist's ids are letters and digits; in an export,
    /// an id of digits alone is one from before, which no link holds.
    /// The live account gives only ids of now.</summary>
    private bool IsLost(string id) =>
        id.Length == 0
        || (options.OpenRepeating is null && id.All(char.IsAsciiDigit));

    /// <summary>Whether a completion is one already had: within a
    /// minute of it, and not of another occurrence.</summary>
    private static bool Same(
        (DateTimeOffset At, DateOnly? Occurrence, DateOnly? Due) had,
        Done completion) =>
        (had.At - completion.At).Duration() < SameCompletion
        && !Apart(had.Occurrence, had.Due, completion);

    /// <summary>
    /// Whether two completions are of different occurrences: both
    /// say which, and no date of one is a date of the other. An
    /// occurrence postponed in Todoist may be placed on the rule's
    /// day here (its occurrence) and on the day it was due there, so
    /// either date may match.
    /// </summary>
    private static bool Apart(
        DateOnly? occurrence,
        DateOnly? due,
        Done completion)
    {
        if (occurrence is null || completion.Occurrence is null)
        {
            return false;
        }

        DateOnly?[] mine = [occurrence, due];
        DateOnly?[] theirs = [completion.Occurrence, completion.Due];
        return !mine.Any(day => day is not null && theirs.Contains(day));
    }

    private static DateTimeOffset? Instant(string? text) =>
        DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var at)
            ? at
            : null;

    /// <summary>The day of <c>2026-11-02</c> or
    /// <c>2026-11-02T09:00:00</c> as written; of an instant in UTC
    /// (<c>2026-11-03T02:00:00Z</c>), the owner's day then.</summary>
    private DateOnly? Day(string? text)
    {
        if (text is null)
        {
            return null;
        }

        if (text.EndsWith('Z'))
        {
            return Instant(text) is { } instant
                ? DateOnly.FromDateTime(
                    TimeZoneInfo.ConvertTime(instant, options.Zone).DateTime)
                : null;
        }

        return DayAsWritten(text);
    }

    private static DateOnly? DayAsWritten(string text) =>
        text.Length >= 10
        && DateOnly.TryParseExact(
            text[..10],
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var day)
            ? day
            : null;

    private static string Count(int n) =>
        n == 1 ? "1 completion" : $"{n} completions";

    private static string Title(string text) =>
        string.IsNullOrWhiteSpace(text) ? Untitled : text.Trim();

    private void Say(
        string kind,
        string what,
        string id,
        string name,
        string detail)
    {
        _report.Add(new TodoistReportLine(kind, what, id, name, detail));
    }

    /// <param name="Title">The task's title at the time.</param>
    /// <param name="ProjectId">Its Todoist project at the time.</param>
    private sealed record Done(
        DateTimeOffset At,
        DateOnly? Occurrence,
        DateOnly? Due,
        string? Title,
        string? ProjectId);
}
