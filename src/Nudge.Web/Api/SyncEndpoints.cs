using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Nudge.Core;
using Nudge.Web.Data;

namespace Nudge.Web.Api;

/// <summary>
/// What a copy of the data, such as the phone's, needs to catch up:
/// everything once, then only what changed since. The change log is
/// the clock: its numbers are handed out by the database in the
/// order changes were saved, so a copy that remembers the last one
/// it saw cannot miss a change or be confused by a clock.
/// </summary>
internal static class SyncEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/sync", SyncAsync)
            .WithName("Sync")
            .Produces<SyncView>()
            .WithSummary("Sync a copy of the data")
            .WithDescription(
                "Without after: every open item, project and context"
                + " (full is true), to replace a copy. With after, the"
                + " cursor of the previous answer: only what changed"
                + " since, the rest as it was. An item, project or"
                + " context in a gone list is no longer open (finished"
                + " or deleted) and is to be dropped; one that comes"
                + " back, after an undo, is in the lists again. Ignore"
                + " a context id on an item that the copy does not"
                + " hold. reminderTimes gives, for the items sent, when"
                + " each reminder fires, worked out in the owner's time"
                + " zone (timeZone) as the server does. A cursor ahead of the server's (the database"
                + " was restored) gives a full answer. Something may"
                + " be sent twice, never missed. Send cursorCheck"
                + " back as check: if the change the cursor names is"
                + " no longer the same one (the database was restored"
                + " and has moved on), the answer is full. next gives,"
                + " for each repeating item sent, where completing or"
                + " skipping its current occurrence now would move it"
                + " and when its reminders would then fire, so a copy"
                + " can move it on while offline; the server's own"
                + " answer, at the next sync, is the one that counts.")
            .Takes(
                new QueryParameter(
                    "after",
                    typeof(long),
                    "The cursor of the previous answer."),
                new QueryParameter(
                    "check",
                    typeof(long),
                    "The cursorCheck of the previous answer."));
    }

    private static async Task<IResult> SyncAsync(
        HttpContext http,
        NudgeDbContext db,
        OwnerTimeZone zone,
        TimeProvider clock)
    {
        try
        {
            var now = clock.GetUtcNow();
            var query = new Query(http);
            var after = query.Long("after");
            var check = query.Long("check");
            var aborted = http.RequestAborted;

            // The cursor is read before the rows, so a change saved
            // in between is sent now and again next time rather than
            // never.
            var cursor = await db.Changes
                .MaxAsync(change => (long?)change.Id, aborted) ?? 0;
            // A restored database numbers its new changes from where
            // the backup ended, so a cursor from before the restore
            // can name a change that is now another one. The check
            // (when that change was made) tells them apart.
            if (after is not { } since
                || since > cursor
                || !await SameChangeAsync(db, since, check, aborted))
            {
                return TypedResults.Ok(
                    await FullAsync(db, zone, now, cursor, aborted));
            }

            var changes = await db.Changes
                .AsNoTracking()
                .Where(change => change.Id > since && change.Id <= cursor)
                .ToListAsync(aborted);
            var touched = await TouchedAsync(db, changes, aborted);
            return TypedResults.Ok(
                await DeltaAsync(db, zone, now, cursor, touched, aborted));
        }
        catch (ApiProblem problem)
        {
            return problem.ToResult(http);
        }
    }

    /// <summary>The check that goes with a cursor: when the change
    /// it names was made, in ticks; null for cursor 0.</summary>
    private static async Task<long?> CheckOfAsync(
        NudgeDbContext db,
        long cursor,
        CancellationToken aborted)
    {
        if (cursor == 0)
        {
            return null;
        }

        var at = await db.Changes
            .Where(change => change.Id == cursor)
            .Select(change => (DateTimeOffset?)change.At)
            .FirstOrDefaultAsync(aborted);
        return at?.UtcTicks;
    }

    /// <summary>False if the change numbered <paramref name="since"/>
    /// is not the one the check was given for. With no check (an
    /// older app) or cursor 0 there is nothing to compare.</summary>
    private static async Task<bool> SameChangeAsync(
        NudgeDbContext db,
        long since,
        long? check,
        CancellationToken aborted)
    {
        if (check is null || since == 0)
        {
            return true;
        }

        return await CheckOfAsync(db, since, aborted) == check;
    }

    private static async Task<SyncView> FullAsync(
        NudgeDbContext db,
        OwnerTimeZone zone,
        DateTimeOffset now,
        long cursor,
        CancellationToken aborted)
    {
        var items = Sorted(
                (await db.Items.ToListAsync(aborted))
                    .Where(item => !item.IsCompleted),
                i => i.Id)
            .ToList();
        var projects = await db.Projects.ToListAsync(aborted);
        var contexts = await db.Contexts.ToListAsync(aborted);
        return new SyncView(
            cursor,
            await CheckOfAsync(db, cursor, aborted),
            true,
            zone.Zone.Id,
            items.Select(ItemView.Of).ToList(),
            ReminderTimes(items, zone),
            Sorted(projects, p => p.Id).Select(ProjectView.Of).ToList(),
            Sorted(contexts, c => c.Id).Select(ContextView.Of).ToList(),
            [],
            [],
            [],
            NextOccurrences(items, zone, now));
    }

    private static async Task<SyncView> DeltaAsync(
        NudgeDbContext db,
        OwnerTimeZone zone,
        DateTimeOffset now,
        long cursor,
        Touched touched,
        CancellationToken aborted)
    {
        var items = Sorted(
                (await db.Items
                    .Where(item => touched.Items.Contains(item.Id))
                    .ToListAsync(aborted))
                .Where(item => !item.IsCompleted),
                i => i.Id)
            .ToList();
        // All projects are read, as few as they are, so that each
        // one's parent is loaded and its parentId is right.
        var projects = (await db.Projects.ToListAsync(aborted))
            .Where(project => touched.Projects.Contains(project.Id))
            .ToList();
        var contexts = await db.Contexts
            .Where(context => touched.Contexts.Contains(context.Id))
            .ToListAsync(aborted);
        return new SyncView(
            cursor,
            await CheckOfAsync(db, cursor, aborted),
            false,
            zone.Zone.Id,
            items.Select(ItemView.Of).ToList(),
            ReminderTimes(items, zone),
            Sorted(projects, p => p.Id).Select(ProjectView.Of).ToList(),
            Sorted(contexts, c => c.Id).Select(ContextView.Of).ToList(),
            Gone(touched.Items, items.Select(i => i.Id)),
            Gone(touched.Projects, projects.Select(p => p.Id)),
            Gone(touched.Contexts, contexts.Select(c => c.Id)),
            NextOccurrences(items, zone, now));
    }

    /// <summary>The items, projects and contexts that the changes
    /// wrote to, read from the rows each entry names.</summary>
    private static async Task<Touched> TouchedAsync(
        NudgeDbContext db,
        IEnumerable<Change> changes,
        CancellationToken aborted)
    {
        var touched = new Touched([], [], []);
        var remindersToLookUp = new HashSet<Guid>();
        foreach (var entry in changes.SelectMany(change => change.Entries))
        {
            var key = Parse(entry.RowKey);
            var before = Parse(entry.Before);
            var after = Parse(entry.After);
            switch (entry.TableName)
            {
                case "Items":
                    AddId(touched.Items, key, "Id");
                    break;
                case "Projects":
                    AddId(touched.Projects, key, "Id");
                    break;
                case "Contexts":
                    AddId(touched.Contexts, key, "Id");
                    break;
                case "ItemContexts":
                    AddId(touched.Items, key, "ItemId");
                    break;
                case "Completions":
                    AddId(touched.Items, before, "ItemId");
                    AddId(touched.Items, after, "ItemId");
                    break;
                case "Reminders":
                    // A changed reminder logs only the columns that
                    // changed, which need not include its item.
                    var found = AddId(touched.Items, before, "ItemId")
                        | AddId(touched.Items, after, "ItemId");
                    if (!found && Id(key, "Id") is { } reminder)
                    {
                        remindersToLookUp.Add(reminder);
                    }

                    break;
            }
        }

        // A context that comes back (an undo of its deletion) is
        // listed again on its items, which the change does not
        // name: send them too. The link rows stay while a context is
        // deleted, so they are read directly.
        if (touched.Contexts.Count > 0)
        {
            var linked = await db.Set<Dictionary<string, object>>("ItemContexts")
                .Where(
                    link => touched.Contexts.Contains(
                        EF.Property<Guid>(link, "ContextId")))
                .Select(link => EF.Property<Guid>(link, "ItemId"))
                .ToListAsync(aborted);
            touched.Items.UnionWith(linked);
        }

        if (remindersToLookUp.Count > 0)
        {
            var owners = await db.Set<Reminder>()
                .Where(reminder => remindersToLookUp.Contains(reminder.Id))
                .Select(reminder => EF.Property<Guid>(reminder, "ItemId"))
                .ToListAsync(aborted);
            touched.Items.UnionWith(owners);
        }

        return touched;
    }

    private static List<ReminderTime> ReminderTimes(
        IEnumerable<Item> items,
        OwnerTimeZone zone)
    {
        var times = new List<ReminderTime>();
        foreach (var item in items)
        {
            foreach (var reminder in Sorted(item.Reminders, r => r.Id))
            {
                if (reminder.FireTime(item, zone.Zone) is { } fireAt)
                {
                    times.Add(new ReminderTime(item.Id, reminder.Id, fireAt));
                }
            }
        }

        return times;
    }

    private static List<NextView> NextOccurrences(
        IEnumerable<Item> items,
        OwnerTimeZone zone,
        DateTimeOffset now)
    {
        var next = new List<NextView>();
        foreach (var item in items)
        {
            if (item.OccurrenceDate is not { } occurrence
                || item.Next(now, zone.Zone) is not { } moved)
            {
                continue;
            }

            var times = new List<NextReminderTime>();
            foreach (var reminder in Sorted(item.Reminders, r => r.Id))
            {
                if (reminder.FireTimeIfDue(item, moved.Date, zone.Zone)
                    is { } fireAt)
                {
                    times.Add(new NextReminderTime(reminder.Id, fireAt));
                }
            }

            next.Add(
                new NextView(
                    item.Id,
                    occurrence,
                    moved.Date,
                    moved.DeferUntil,
                    times));
        }

        return next;
    }

    private static JsonObject? Parse(string? json)
    {
        return json is null ? null : JsonNode.Parse(json) as JsonObject;
    }

    private static Guid? Id(
        JsonObject? row,
        string column)
    {
        return row?[column] is JsonValue value
            && value.TryGetValue<string>(out var text)
            && Guid.TryParse(text, out var id)
                ? id
                : null;
    }

    private static bool AddId(
        HashSet<Guid> ids,
        JsonObject? row,
        string column)
    {
        if (Id(row, column) is not { } id)
        {
            return false;
        }

        ids.Add(id);
        return true;
    }

    private static List<Guid> Gone(
        IEnumerable<Guid> touched,
        IEnumerable<Guid> open)
    {
        return Sorted(touched.Except(open), id => id).ToList();
    }

    private static IEnumerable<T> Sorted<T>(
        IEnumerable<T> rows,
        Func<T, Guid> id)
    {
        return rows.OrderBy(row => id(row).ToString(), StringComparer.Ordinal);
    }

    private sealed record Touched(
        HashSet<Guid> Items,
        HashSet<Guid> Projects,
        HashSet<Guid> Contexts);
}

/// <summary>One answer of the sync endpoint.</summary>
/// <param name="Cursor">The number of the last change this answer
/// covers; send it as after next time.</param>
/// <param name="CursorCheck">When the change the cursor names was
/// made, in ticks; send it as check next time. Null for cursor 0.
/// </param>
/// <param name="Full">True if this is everything, to replace the
/// copy; false if it is only what changed.</param>
/// <param name="TimeZone">The owner's time zone, an IANA id such as
/// Europe/London, in which due dates and times are meant.</param>
/// <param name="Items">Open items: not finished and not deleted.
/// </param>
/// <param name="ReminderTimes">When each reminder of the items sent
/// fires; a relative reminder of an item with no due date has none.
/// </param>
/// <param name="ItemsGone">Items that changed and are no longer
/// open; always empty on a full answer.</param>
/// <param name="Next">For each repeating item sent, where completing
/// or skipping it now would move it.</param>
public sealed record SyncView(
    long Cursor,
    long? CursorCheck,
    bool Full,
    string TimeZone,
    IReadOnlyList<ItemView> Items,
    IReadOnlyList<ReminderTime> ReminderTimes,
    IReadOnlyList<ProjectView> Projects,
    IReadOnlyList<ContextView> Contexts,
    IReadOnlyList<Guid> ItemsGone,
    IReadOnlyList<Guid> ProjectsGone,
    IReadOnlyList<Guid> ContextsGone,
    IReadOnlyList<NextView> Next);

/// <summary>
/// Where a repeating item moves if its current occurrence is
/// completed or skipped at the time of the sync. An item that is
/// completed on another day, after completion, can come out
/// differently on the server.
/// </summary>
/// <param name="ItemId">The item.</param>
/// <param name="Occurrence">The current occurrence this is after.
/// </param>
/// <param name="Date">The next occurrence and new due date; the due
/// time stays.</param>
/// <param name="DeferUntil">The new defer date; null if none.</param>
/// <param name="ReminderTimes">When each reminder would fire then.
/// </param>
public sealed record NextView(
    Guid ItemId,
    DateOnly Occurrence,
    DateOnly Date,
    DateOnly? DeferUntil,
    IReadOnlyList<NextReminderTime> ReminderTimes);

/// <summary>When one reminder fires for the next occurrence.</summary>
public sealed record NextReminderTime(
    Guid ReminderId,
    DateTimeOffset FireAt);

/// <summary>When one reminder fires.</summary>
public sealed record ReminderTime(
    Guid ItemId,
    Guid ReminderId,
    DateTimeOffset FireAt);
