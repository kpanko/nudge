using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Nudge.Core;
using Nudge.Web.Data;

namespace Nudge.Web.Components;

/// <summary>A context and its next actions; a null context is the
/// group of next actions without one.</summary>
public sealed record ContextGroup(
    Context? Context,
    IReadOnlyList<Item> Items);

/// <summary>A project with its place in the tree.</summary>
/// <param name="Depth">0 for a project at the top.</param>
/// <param name="OpenItems">Its open items, not those of the projects
/// under it.</param>
/// <param name="HasNextAction">Whether one of those is a next
/// action.</param>
public sealed record ProjectLine(
    Project Project,
    int Depth,
    int OpenItems,
    bool HasNextAction);

/// <summary>A project as a link to its page: what a project's page
/// sends its live part for the parent and the projects in it, until
/// that part has read them itself.</summary>
public sealed record ProjectLink(
    Guid Id,
    string Name);

/// <summary>A reminder that has fired, on an item still open.
/// </summary>
/// <param name="Phone">What the delivery log says about this firing,
/// or null if the phone has reported nothing on it.</param>
/// <param name="SnoozedUntil">When it comes back, while it is
/// snoozed.</param>
public sealed record OpenReminder(
    Item Item,
    Reminder Reminder,
    DateTimeOffset FiredAt,
    FiringOnPhone? Phone = null,
    DateTimeOffset? SnoozedUntil = null);

/// <summary>The Notifications page's rows, by where each reminder
/// stands, as the phone's Notifications tab groups them.</summary>
/// <param name="Active">Wanting an answer now, earliest first.
/// </param>
/// <param name="Snoozed">Quiet until its snooze ends; the first to
/// come back is first.</param>
/// <param name="Missed">Not answered: dismissed, or old with no word
/// from a phone that it was shown.</param>
public sealed record OpenReminders(
    IReadOnlyList<OpenReminder> Active,
    IReadOnlyList<OpenReminder> Snoozed,
    IReadOnlyList<OpenReminder> Missed)
{
    public static readonly OpenReminders None = new([], [], []);

    /// <summary>What the navigation counts: all but the snoozed.
    /// </summary>
    public int Unanswered => Active.Count + Missed.Count;

    public bool IsEmpty => Unanswered + Snoozed.Count == 0;
}

/// <summary>The reminders that have come due on open items and are
/// neither snoozed nor dismissed, and when the next one comes due.
/// </summary>
public sealed record ReminderAlerts(
    IReadOnlyList<OpenReminder> Due,
    DateTimeOffset? Next);

/// <summary>One firing of a reminder in the delivery log, with
/// everything the phone reported on it, oldest first.</summary>
/// <param name="Title">The item's title, or null if the server does
/// not have the item.</param>
/// <param name="Deleted">Whether the item is deleted, so has no
/// page.</param>
public sealed record LoggedFiring(
    Guid ItemId,
    string? Title,
    bool Deleted,
    DateTimeOffset FireAt,
    IReadOnlyList<Delivery> Entries);

/// <summary>What the weekly review goes through.</summary>
public sealed record Review(
    int InboxCount,
    IReadOnlyList<Project> ProjectsWithoutNextAction,
    IReadOnlyList<Item> Waiting,
    IReadOnlyList<Item> Someday,
    IReadOnlyList<Item> Overdue,
    IReadOnlyList<Item> NextSevenDays);

/// <summary>The Today view's rows: open items due before today, on
/// today, and on the seven days after it.</summary>
public sealed record Agenda(
    IReadOnlyList<Item> Overdue,
    IReadOnlyList<Item> Today,
    IReadOnlyList<Item> NextSevenDays)
{
    /// <summary>What the Today link counts: overdue and due today,
    /// but not a checklist's items, though they are listed.</summary>
    public int Count => Overdue
        .Concat(Today)
        .Count(item => !UiQueries.OnChecklist(item));

    public bool IsEmpty => Overdue.Count == 0
        && Today.Count == 0
        && NextSevenDays.Count == 0;

    /// <summary>The owner's today it was made for, so that a view
    /// tells deferred rows apart by the same day.</summary>
    public DateOnly Day { get; init; }
}

/// <summary>The counts the navigation shows beside its views.
/// </summary>
/// <param name="Inbox">Open items in the inbox, but not a
/// checklist's.</param>
/// <param name="Today">Overdue and due today, as
/// <see cref="Agenda.Count"/>.</param>
/// <param name="Unanswered">Reminders on the Notifications page, but
/// not the snoozed ones.</param>
public sealed record ViewCounts(
    int Inbox,
    int Today,
    int Unanswered);

/// <summary>
/// What the web UI's pages show, read without tracking so that
/// nothing read here is part of a write. Open items are those not
/// completed for good (deleted ones are never read). "Today" is the
/// owner's, in their time zone.
/// </summary>
public sealed class UiQueries(
    NudgeDbContext db,
    TimeProvider clock,
    OwnerTimeZone zone)
{
    /// <summary>How many recent changes the change page shows.
    /// </summary>
    public const int RecentChanges = 50;

    public TimeZoneInfo Zone => zone.Zone;

    /// <summary>The owner's date now.</summary>
    public DateOnly Today()
    {
        return DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone.Zone).DateTime);
    }

    public DateTimeOffset Now()
    {
        return clock.GetUtcNow();
    }

    /// <summary>Whether the item is put off until after today.
    /// </summary>
    public bool IsDeferred(Item item)
    {
        return item.DeferUntil is { } until && until > Today();
    }

    /// <summary>Whether the item is on a checklist, a project whose
    /// items are neither next actions nor counted.</summary>
    public static bool OnChecklist(Item item)
    {
        return item.Project?.IsChecklist == true;
    }

    public async Task<IReadOnlyList<Item>> ListAsync(
        ItemState state,
        CancellationToken cancellationToken = default)
    {
        return Ordered(
            (await OpenItemsAsync(cancellationToken))
                .Where(item => item.State == state));
    }

    /// <summary>
    /// The next actions that are not deferred past today, nor on a
    /// checklist, under each of their contexts (so one with two
    /// contexts is under both), contexts by name, and those without a
    /// context last.
    /// </summary>
    public async Task<IReadOnlyList<ContextGroup>> NextActionsAsync(
        CancellationToken cancellationToken = default)
    {
        var items = (await OpenItemsAsync(cancellationToken))
            .Where(item => item.State == ItemState.NextAction)
            .Where(item => !IsDeferred(item) && !OnChecklist(item))
            .ToList();
        var groups = items
            .SelectMany(item => item.Contexts.Select(c => (c, item)))
            .GroupBy(pair => pair.c.Id)
            .Select(
                group => new ContextGroup(
                    group.First().c,
                    Ordered(group.Select(pair => pair.item))))
            .OrderBy(g => g.Context!.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var none = items.Where(item => item.Contexts.Count == 0).ToList();
        if (none.Count > 0)
        {
            groups.Add(new ContextGroup(null, Ordered(none)));
        }

        return groups;
    }

    /// <summary>Every project, as a tree in name order.</summary>
    public async Task<IReadOnlyList<ProjectLine>> ProjectTreeAsync(
        CancellationToken cancellationToken = default)
    {
        var projects = await ProjectsAsync(cancellationToken);
        var open = await OpenItemsAsync(cancellationToken);
        var lines = new List<ProjectLine>();

        void Add(
            Project? parent,
            int depth)
        {
            foreach (var project in projects
                .Where(p => p.Parent?.Id == parent?.Id)
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            {
                var items = open
                    .Where(item => item.Project?.Id == project.Id)
                    .ToList();
                lines.Add(
                    new ProjectLine(
                        project,
                        depth,
                        items.Count,
                        items.Any(i => i.State == ItemState.NextAction)));
                Add(project, depth + 1);
            }
        }

        Add(null, 0);
        return lines;
    }

    public async Task<IReadOnlyList<Project>> ProjectsAsync(
        CancellationToken cancellationToken = default)
    {
        return await db.Projects
            .AsNoTracking()
            .Include(p => p.Parent)
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<Project?> ProjectAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return (await ProjectsAsync(cancellationToken))
            .SingleOrDefault(p => p.Id == id);
    }

    /// <summary>The open items directly in a project.</summary>
    public async Task<IReadOnlyList<Item>> ProjectItemsAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        return Ordered(
            (await OpenItemsAsync(cancellationToken))
                .Where(item => item.Project?.Id == projectId));
    }

    /// <summary>The projects and contexts a capture can name with #
    /// and @: those not deleted.</summary>
    public async Task<CaptureNames> CaptureNamesAsync(
        CancellationToken cancellationToken = default)
    {
        return CaptureNames.Of(
            await ProjectsAsync(cancellationToken),
            await ContextsAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<Context>> ContextsAsync(
        CancellationToken cancellationToken = default)
    {
        return (await db.Contexts
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>An item, open or finished; null if there is none or
    /// it was deleted.</summary>
    public async Task<Item?> ItemAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return await db.Items
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    }

    /// <summary>A reminder no phone has shown is active this long
    /// after it was last due, as the web page's alerts and a phone new
    /// to it (Firings.SHOW_FOR_MS) would show it.</summary>
    private static readonly TimeSpan ActiveFor = TimeSpan.FromDays(1);

    /// <summary>
    /// Reminders that have fired on items that are still open: each
    /// reminder's fire time for the item as it stands (so for the
    /// current occurrence of a repeating item) is in the past. One
    /// stays here until the item is completed or rescheduled, or the
    /// reminder removed.
    /// Each comes with what the delivery log says about it.
    /// </summary>
    public async Task<OpenReminders> OpenRemindersAsync(
        CancellationToken cancellationToken = default)
    {
        var now = Now();
        return await GroupedAsync(
            Fired(await OpenItemsAsync(cancellationToken), now),
            now,
            cancellationToken);
    }

    /// <summary>Every reminder of <paramref name="open"/> that has
    /// fired by <paramref name="now"/>.</summary>
    private List<OpenReminder> Fired(
        IReadOnlyList<Item> open,
        DateTimeOffset now)
    {
        return open
            .SelectMany(
                item => item.Reminders.Select(
                    reminder => (
                        item,
                        reminder,
                        at: FireTime(item, reminder))))
            .Where(r => r.at is { } at && at <= now)
            .Select(r => new OpenReminder(r.item, r.reminder, r.at!.Value))
            .ToList();
    }

    /// <summary>
    /// The reminders of <paramref name="fired"/> by where they stand,
    /// each with what the delivery log says about it; one rescheduled
    /// on the phone is left out.
    /// </summary>
    private async Task<OpenReminders> GroupedAsync(
        IReadOnlyList<OpenReminder> fired,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (fired.Count == 0)
        {
            return OpenReminders.None;
        }

        var log = await DeliveryLog.FiringsAsync(
            db,
            fired.Min(r => r.FiredAt),
            cancellationToken);
        var open = fired
            .Select(
                r => r with
                {
                    Phone = log.GetValueOrDefault(
                        new FiringKey(r.Reminder.Id, r.FiredAt)),
                })
            .Where(r => r.Phone?.Answer != DeliveryKind.Rescheduled)
            .OrderBy(r => r.FiredAt)
            .ToLookup(r => r.Phone?.SnoozedPast(now) == true);
        var due = open[false]
            .ToLookup(r => IsMissed(r, now));
        return new OpenReminders(
            due[false].ToList(),
            open[true]
                .Select(r => r with { SnoozedUntil = r.Phone!.SnoozedUntil })
                .OrderBy(r => r.SnoozedUntil)
                .ToList(),
            due[true].ToList());
    }

    /// <summary>Whether a reminder that is due and not snoozed counts
    /// as missed: dismissed, or last due over a day ago with no word
    /// from a phone that it was shown. A phone that showed it keeps it
    /// up until it is answered. No word is not proof: the phone may
    /// have been offline since, and the log goes back only
    /// <see cref="DeliveryLog.KeepFor"/>.</summary>
    private static bool IsMissed(
        OpenReminder reminder,
        DateTimeOffset now)
    {
        var phone = reminder.Phone;
        if (phone?.Answer == DeliveryKind.Dismissed)
        {
            return true;
        }

        var due = phone?.SnoozedUntil is { } end && end > reminder.FiredAt
            ? end
            : reminder.FiredAt;
        return phone?.ShownAt is null && due <= now - ActiveFor;
    }

    /// <summary>
    /// What the web page's reminder alerts need: every reminder on the
    /// Notifications page (<see cref="OpenRemindersAsync"/>) but those
    /// snoozed or dismissed, and the instant the next one comes due, if
    /// any, so the page can ask again then.
    /// </summary>
    public async Task<ReminderAlerts> AlertsAsync(
        CancellationToken cancellationToken = default)
    {
        var now = Now();
        var open = await OpenItemsAsync(cancellationToken);
        var reminders = await GroupedAsync(
            Fired(open, now),
            now,
            cancellationToken);
        var due = reminders.Active
            .Concat(reminders.Missed)
            .Where(r => r.Phone?.Answer != DeliveryKind.Dismissed)
            .OrderBy(r => r.FiredAt)
            .ToList();
        var next = open
            .SelectMany(
                item => item.Reminders.Select(
                    reminder => FireTime(item, reminder)))
            .Where(at => at > now)
            .Min();
        return new ReminderAlerts(due, next);
    }

    /// <summary>Whether the reminder of an open item fires at that
    /// instant, as the item stands.</summary>
    public async Task<bool> FiresAtAsync(
        Guid itemId,
        Guid reminderId,
        DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        return await ItemAsync(itemId, cancellationToken)
                is { IsCompleted: false } item
            && item.Reminders.Any(
                reminder => reminder.Id == reminderId
                    && FireTime(item, reminder) == at);
    }

    /// <summary>How many days back the delivery log page goes.
    /// </summary>
    public const int DeliveryDays = 7;

    /// <summary>
    /// The delivery log of the last <see cref="DeliveryDays"/> days,
    /// by the firing's time: the latest first, up to now.
    /// </summary>
    public async Task<IReadOnlyList<LoggedFiring>> DeliveriesAsync(
        CancellationToken cancellationToken = default)
    {
        var now = Now();
        var since = now.AddDays(-DeliveryDays);
        var entries = await db.Deliveries
            .AsNoTracking()
            .Where(delivery => delivery.FireAt >= since)
            .ToListAsync(cancellationToken);
        var itemIds = entries.Select(e => e.ItemId).Distinct().ToList();
        var titles = await db.Items
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(item => itemIds.Contains(item.Id))
            .ToDictionaryAsync(
                item => item.Id,
                item => (item.Title, item.IsDeleted),
                cancellationToken);
        return entries
            .Where(e => e.FireAt <= now)
            .GroupBy(e => new FiringKey(e.ReminderId, e.FireAt))
            .Select(
                group => new LoggedFiring(
                    group.First().ItemId,
                    titles.TryGetValue(group.First().ItemId, out var t)
                        ? t.Title
                        : null,
                    t.IsDeleted,
                    group.Key.FireAt,
                    group.OrderBy(e => e.At).ToList()))
            .OrderByDescending(firing => firing.FireAt)
            .ToList();
    }

    /// <summary>
    /// The navigation's counts: the inbox page's rows not on a
    /// checklist, the Today link's count
    /// (<see cref="AgendaCountAsync"/>), and the reminders that want an
    /// answer (<see cref="OpenReminders.Unanswered"/>). One on a
    /// checklist counts too: it must not go unseen.
    /// </summary>
    public async Task<ViewCounts> CountsAsync(
        CancellationToken cancellationToken = default)
    {
        var open = await OpenItemsAsync(cancellationToken);
        var now = Now();
        return new ViewCounts(
            InboxCount(open),
            await AgendaCountAsync(cancellationToken),
            (await GroupedAsync(Fired(open, now), now, cancellationToken))
                .Unanswered);
    }

    /// <summary>
    /// The weekly review: the inbox to empty, projects that have no
    /// next action of their own (a checklist needs none), waiting and someday to look over,
    /// open items overdue (due before today) and those due in the
    /// next seven days (today and the six after it).
    /// </summary>
    public async Task<Review> ReviewAsync(
        CancellationToken cancellationToken = default)
    {
        var open = await OpenItemsAsync(cancellationToken);
        var today = Today();
        var projects = await ProjectTreeAsync(cancellationToken);
        return new Review(
            InboxCount(open),
            projects
                .Where(line => !line.HasNextAction
                    && !line.Project.IsChecklist)
                .Select(line => line.Project)
                .ToList(),
            Ordered(open.Where(item => item.State == ItemState.WaitingFor)),
            Ordered(open.Where(item => item.State == ItemState.Someday)),
            Ordered(open.Where(item => item.DueDate < today)),
            Ordered(
                open.Where(
                    item => item.DueDate >= today
                        && item.DueDate < today.AddDays(7))));
    }

    private static int InboxCount(IEnumerable<Item> open)
    {
        return open.Count(
            item => item.State == ItemState.Inbox && !OnChecklist(item));
    }

    /// <summary>The Today view, from the owner's today. Only the items
    /// it may show are loaded (see <see cref="OnAgenda"/>); the rest
    /// of the rules, and the order, are <see cref="AgendaOf"/>'s.
    /// </summary>
    public async Task<Agenda> AgendaAsync(
        CancellationToken cancellationToken = default)
    {
        var today = Today();
        var items = await db.Items
            .AsNoTracking()
            .Where(OnAgenda(today, today.AddDays(7)))
            .ToListAsync(cancellationToken);
        return AgendaOf(items, today);
    }

    /// <summary>
    /// What the Today link counts: items overdue or due today, by
    /// <see cref="AgendaOf"/>'s rules and not on a checklist, counted
    /// in the database without loading any item.
    /// </summary>
    public async Task<int> AgendaCountAsync(
        CancellationToken cancellationToken = default)
    {
        var today = Today();
        return await db.Items
            .IgnoreAutoIncludes()
            .Where(OnAgenda(today, today))
            .Where(item => item.Project == null || !item.Project.IsChecklist)
            .CountAsync(cancellationToken);
    }

    /// <summary>The rules of <see cref="AgendaOf"/> as a query, for
    /// items due up to <paramref name="last"/>. Deleted items are
    /// left out by the query filter.</summary>
    private static Expression<Func<Item, bool>> OnAgenda(
        DateOnly today,
        DateOnly last)
    {
        return item => item.CompletedAt == null
            && item.State != ItemState.Someday
            && (item.DeferUntil == null
                || item.DeferUntil <= today
                || item.DueDate > today)
            && item.DueDate != null
            && item.DueDate <= last;
    }

    /// <summary>
    /// The Today view on <paramref name="today"/>: items not completed
    /// or deleted, in any list but Someday/maybe, with a due date
    /// before today (Overdue), on it (Today), or on one of the seven
    /// days after it (Next seven days). Overdue and Today leave out
    /// items deferred past today; Next seven days keeps them, for
    /// planning the week, and the view draws them as not yet
    /// actionable. Each group by date, then due time (a time before
    /// none), then priority (high first), then title.
    /// </summary>
    public static Agenda AgendaOf(
        IEnumerable<Item> items,
        DateOnly today)
    {
        var shown = items
            .Where(item => !item.IsCompleted && !item.IsDeleted)
            .Where(item => item.State != ItemState.Someday)
            .Where(item => !(item.DeferUntil > today)
                || item.DueDate > today)
            .Where(item => item.DueDate <= today.AddDays(7))
            .OrderBy(item => item.DueDate)
            .ThenBy(item => item.DueTime is null)
            .ThenBy(item => item.DueTime)
            .ThenByDescending(item => item.Priority)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id)
            .ToList();
        return new Agenda(
            shown.Where(item => item.DueDate < today).ToList(),
            shown.Where(item => item.DueDate == today).ToList(),
            shown.Where(item => item.DueDate > today).ToList())
        {
            Day = today,
        };
    }

    /// <summary>What the search page finds for a query (see
    /// <see cref="ItemSearch"/>); nothing is read for a query of no
    /// words.</summary>
    public async Task<SearchResults> SearchAsync(
        string? query,
        CancellationToken cancellationToken = default)
    {
        if (ItemSearch.Words(query).Count == 0)
        {
            return SearchResults.None;
        }

        return ItemSearch.Find(
            await OpenItemsAsync(cancellationToken),
            await ProjectsAsync(cancellationToken),
            query);
    }

    public async Task<Change?> ChangeAsync(
        long id,
        CancellationToken cancellationToken = default)
    {
        return await db.Changes
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<Change>> ChangesAsync(
        CancellationToken cancellationToken = default)
    {
        return await db.Changes
            .AsNoTracking()
            .OrderByDescending(c => c.Id)
            .Take(RecentChanges)
            .ToListAsync(cancellationToken);
    }

    private async Task<List<Item>> OpenItemsAsync(
        CancellationToken cancellationToken)
    {
        return (await db.Items
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .Where(item => !item.IsCompleted)
            .ToList();
    }

    /// <summary>
    /// When a reminder fires for the item in the owner's zone, or
    /// null if it does not, as <see cref="Reminder.FireTime"/> says.
    /// A fire time past the last instant there is (an offset from a
    /// due date at the end of the calendar) does not fire either,
    /// rather than failing the whole page or list it is read for.
    /// </summary>
    private DateTimeOffset? FireTime(
        Item item,
        Reminder reminder)
    {
        try
        {
            return reminder.FireTime(item, zone.Zone);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Items with a due date first, earliest first, then
    /// by title.</summary>
    private static List<Item> Ordered(IEnumerable<Item> items)
    {
        return items
            .OrderBy(item => item.DueDate ?? DateOnly.MaxValue)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id)
            .ToList();
    }
}
