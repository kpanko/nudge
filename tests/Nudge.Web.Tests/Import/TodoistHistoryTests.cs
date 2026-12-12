using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nudge.Core;
using Nudge.Web.Data;
using Nudge.Web.Import;

namespace Nudge.Web.Tests.Import;

/// <summary>
/// The history import from a Todoist export, on invented exports in
/// the export's layout.
/// </summary>
public sealed class TodoistHistoryTests : IDisposable
{
    private const string Plants = "a1b2c3d4e5f6g7h8";
    private const string Garden = "p1q2r3s4t5u6v7w8";
    private const string Taxes = "t1a2x3e4s5f6i7l8";
    private const string Lost = "2220000000000001";

    private static readonly TimeZoneInfo Chicago =
        TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    private readonly TestDatabase _database = new();
    private readonly List<string> _activities = [];
    private readonly List<string> _tasks = [];
    // Todoist's event ids are larger than any integer type holds.
    private System.Numerics.BigInteger _nextEvent =
        System.Numerics.BigInteger.Parse(
            "2116186855296047432305947599967229296",
            System.Globalization.CultureInfo.InvariantCulture);

    public TodoistHistoryTests()
    {
        // What the state import would have made: a repeating task
        // linked by its Todoist id, and a project.
        using var db = _database.NewContext();
        var garden = new Project("Garden");
        var plants = new Item("Water plants")
        {
            State = ItemState.NextAction,
            Project = garden,
        };
        plants.Repeat(
            RecurrenceRule.Parse("FREQ=WEEKLY;BYDAY=FR"),
            RecurrenceMode.FixedSchedule,
            new DateOnly(2031, 3, 7));
        db.Projects.Add(garden);
        db.Items.Add(plants);
        db.TodoistLinks.Add(new TodoistLink(
            TodoistKinds.Project,
            Garden,
            garden.Id,
            "{}"));
        db.TodoistLinks.Add(new TodoistLink(
            TodoistKinds.Item,
            Plants,
            plants.Id,
            "{}"));
        db.SaveChanges();
    }

    public void Dispose()
    {
        _database.Dispose();
    }

    private void Event(
        string type,
        string taskId,
        string at,
        string content,
        object? extra = null)
    {
        var data = new Dictionary<string, object?>
        {
            ["content"] = content,
            ["note_count"] = 0,
            ["client"] = "invented",
        };
        if (extra is not null)
        {
            foreach (var property in extra.GetType().GetProperties())
            {
                data[property.Name] = property.GetValue(extra);
            }
        }

        _activities.Add(JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["event_date"] = at,
            ["event_type"] = type,
            ["extra_data"] = data,
            ["extra_data_id"] = null,
            ["id"] = "event-id",
            ["initiator_id"] = null,
            ["object_id"] = taskId,
            ["object_type"] = "item",
            ["parent_item_id"] = null,
            ["parent_project_id"] = Garden,
        }).Replace(
            "\"event-id\"",
            (_nextEvent++).ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            StringComparison.Ordinal));
    }

    private void Completed(
        string taskId,
        string at,
        string content = "Water plants",
        object? extra = null) =>
        Event("completed", taskId, at, content, extra);

    private void ExportTask(
        string id,
        string content,
        bool completed,
        string? dateCompleted = null,
        string? due = null,
        bool recurring = false,
        string? description = "",
        string? section = null)
    {
        _tasks.Add(JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = id,
            ["content"] = content,
            ["description"] = description,
            ["project_id"] = Garden,
            ["section_id"] = section,
            ["is_completed"] = completed,
            ["is_deleted"] = false,
            ["date_completed"] = dateCompleted,
            ["due"] = due is null
                ? null
                : new Dictionary<string, object?>
                {
                    ["date"] = due,
                    ["is_recurring"] = recurring,
                    ["lang"] = "en",
                    ["string"] = "invented",
                    ["timezone"] = null,
                },
            ["labels"] = Array.Empty<string>(),
        }));
    }

    private MemoryStream Zip(bool withActivities = true)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            void Add(string name, IEnumerable<string> rows)
            {
                using var writer = new StreamWriter(
                    zip.CreateEntry(name).Open(),
                    Encoding.UTF8);
                writer.Write("[" + string.Join(",", rows) + "]");
            }

            if (withActivities)
            {
                // Split across two files, as a large export is.
                var half = _activities.Count / 2;
                Add("archive/activities_0000.json", _activities.Take(half));
                Add("archive/activities_0001.json", _activities.Skip(half));
            }

            Add("archive/items_0000.json", _tasks);
            Add("archive/labels_0000.json", []);
            Add("archive/user.json", []);
        }

        stream.Position = 0;
        return stream;
    }

    private async Task<(Change? Change, TodoistHistory Import)> ImportAsync()
    {
        using var zip = Zip();
        var export = TodoistExport.Read(zip);
        await using var db = _database.NewContext();
        db.Source = ImportCommand.Source;
        var import = new TodoistHistory(
            db,
            new TodoistHistoryOptions(Chicago));
        await import.RunAsync(export, default);
        await db.SaveChangesAsync();
        return (db.LastChange, import);
    }

    private List<Completion> CompletionsOf(string title)
    {
        using var db = _database.NewContext();
        var item = db.Items.IgnoreQueryFilters().Single(i => i.Title == title);
        return db.Completions
            .Where(c => c.ItemId == item.Id)
            .AsEnumerable()
            .OrderBy(c => c.CompletedAt)
            .ToList();
    }

    private Item ItemCalled(string title)
    {
        using var db = _database.NewContext();
        return db.Items.IgnoreQueryFilters().Single(i => i.Title == title);
    }

    private static DateTimeOffset Utc(string text) =>
        DateTimeOffset.Parse(
            text,
            System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task CompletionsOfAnImportedTask_GoOnItsItem_LeavingItAsItIs()
    {
        ExportTask(Plants, "Water plants", completed: false);
        Completed(Plants, "2026-10-30T14:00:00.000000Z", extra: new
        {
            is_recurring = true,
            completed_due_date = "2026-10-30T05:00:00.000000Z",
            completed_due_date_local = "2026-10-30T00:00:00",
        });
        Completed(Plants, "2026-11-06T15:30:12.123456Z", extra: new
        {
            is_recurring = true,
            completed_due_date_local = "2026-11-06T00:00:00",
        });

        var (change, import) = await ImportAsync();

        Assert.NotNull(change);
        var completions = CompletionsOf("Water plants");
        Assert.Equal(
            [Utc("2026-10-30T14:00:00Z"), Utc("2026-11-06T15:30:12.123456Z")],
            completions.Select(c => c.CompletedAt));
        Assert.Equal(new DateOnly(2026, 10, 30), completions[0].OccurrenceDate);
        Assert.Equal(new DateOnly(2026, 10, 30), completions[0].DueDate);
        var item = ItemCalled("Water plants");
        Assert.False(item.IsCompleted);
        Assert.Equal(new DateOnly(2031, 3, 7), item.DueDate);
        Assert.Equal(2, import.Counts.Recorded);
        Assert.Equal(0, import.Counts.ItemsCreated);
        Assert.Contains(
            import.Report,
            l => l is { Kind: "recorded", What: "item", TodoistId: Plants }
                && l.Detail == "2 completions");
    }

    [Fact]
    public async Task ATaskNoLongerInTodoist_BecomesAFinishedItem()
    {
        ExportTask(
            Taxes,
            "File taxes",
            completed: true,
            dateCompleted: "2026-04-10T16:00:00Z",
            due: "2026-04-15",
            description: "Forms in the blue folder");
        Completed(Taxes, "2025-04-12T16:00:00.000000Z", "File taxes", new
        {
            due_date = "2025-04-16T04:59:59.000000Z",
        });
        Completed(Taxes, "2026-04-10T16:00:00.000000Z", "File taxes");

        var (_, import) = await ImportAsync();

        var item = ItemCalled("File taxes");
        Assert.True(item.IsCompleted);
        Assert.Equal(Utc("2026-04-10T16:00:00Z"), item.CompletedAt);
        Assert.Equal("Forms in the blue folder", item.Notes);
        Assert.Equal("Garden", item.Project?.Name);
        Assert.Equal(ItemState.NextAction, item.State);
        Assert.Null(item.Recurrence);
        var completions = CompletionsOf("File taxes");
        Assert.Equal(2, completions.Count);

        // An old event's due date is an instant at the end of the day.
        Assert.Equal(new DateOnly(2025, 4, 15), completions[0].DueDate);
        Assert.Null(completions[0].OccurrenceDate);
        Assert.Equal(1, import.Counts.ItemsCreated);
        await using var db = _database.NewContext();
        var link = db.TodoistLinks.Single(l => l.TodoistId == Taxes);
        Assert.Equal(TodoistKinds.History, link.Kind);
        Assert.Equal(item.Id, link.TargetId);
    }

    [Fact]
    public async Task ACompletionTakenBack_IsDropped()
    {
        Completed(Plants, "2026-11-06T15:00:00.000000Z");
        Event("uncompleted", Plants, "2026-11-06T15:05:00.000000Z",
            "Water plants");
        Completed(Plants, "2026-11-07T09:00:00.000000Z");

        var (_, import) = await ImportAsync();

        Assert.Equal(
            [Utc("2026-11-07T09:00:00Z")],
            CompletionsOf("Water plants").Select(c => c.CompletedAt));
        Assert.Equal(1, import.Counts.Undone);
    }

    [Fact]
    public async Task ARepeatWithinAMinute_CountsOnce_UnlessAnotherOccurrence()
    {
        Completed(Plants, "2026-11-06T15:00:00.000000Z");
        Completed(Plants, "2026-11-06T15:00:40.000000Z");

        // Catching up: two occurrences done a few seconds apart.
        Completed(Plants, "2026-11-20T15:00:00.000000Z", extra: new
        {
            is_recurring = true,
            completed_due_date_local = "2026-11-13T00:00:00",
        });
        Completed(Plants, "2026-11-20T15:00:05.000000Z", extra: new
        {
            is_recurring = true,
            completed_due_date_local = "2026-11-20T00:00:00",
        });

        var (_, import) = await ImportAsync();

        Assert.Equal(3, CompletionsOf("Water plants").Count);
        Assert.Equal(1, import.Counts.Collapsed);
    }

    [Fact]
    public async Task APostponedOccurrence_DoneInBothApps_CountsOnce()
    {
        // Done here: the Friday occurrence, postponed to Sunday.
        await using (var db = _database.NewContext())
        {
            db.Source = "web";
            var plants = db.Items.Single(i => i.Title == "Water plants");
            plants.RecordPastCompletion(
                Utc("2026-11-22T15:00:00Z"),
                new DateOnly(2026, 11, 20),
                new DateOnly(2026, 11, 22));
            await db.SaveChangesAsync();
        }

        // ...and in Todoist, which knows it by the day it was due.
        Completed(Plants, "2026-11-22T15:00:30.000000Z", extra: new
        {
            is_recurring = true,
            completed_due_date_local = "2026-11-22T00:00:00",
        });

        var (_, import) = await ImportAsync();

        Assert.Single(CompletionsOf("Water plants"));
        Assert.Equal(1, import.Counts.AlreadyThere);
    }

    /// <summary>A finished item as the activity log makes it: title
    /// and project only.</summary>
    private void FinishedFromTheLog(string taskId, string title, string at)
    {
        using var db = _database.NewContext();
        db.Source = ImportCommand.Source;
        var garden = db.Projects.Single(p => p.Name == "Garden");
        var spring = new Project("Spring");
        var item = new Item(title)
        {
            State = ItemState.NextAction,
            Project = garden,
        };
        item.Complete(Utc(at), Chicago);
        db.Projects.Add(spring);
        db.Items.Add(item);
        db.TodoistLinks.Add(new TodoistLink(
            TodoistKinds.Section,
            Section,
            spring.Id,
            "{}"));
        db.TodoistLinks.Add(new TodoistLink(
            TodoistKinds.History,
            taskId,
            item.Id,
            "{}"));
        db.SaveChanges();
    }

    private const string Section = "s1e2c3t4i5o6n7x8";

    [Fact]
    public async Task AFinishedItemFromTheLog_GetsTheExportsNotesAndSection()
    {
        FinishedFromTheLog(Taxes, "File taxes", "2026-11-20T16:00:00Z");
        Completed(Taxes, "2026-11-20T16:00:00.000000Z", "File taxes");
        ExportTask(
            Taxes,
            "File taxes",
            completed: false,
            description: "Forms in the blue folder",
            section: Section);

        var (_, import) = await ImportAsync();

        var item = ItemCalled("File taxes");
        Assert.Equal("Forms in the blue folder", item.Notes);
        await using var db = _database.NewContext();
        Assert.Equal(
            "Spring",
            db.Items.Include(i => i.Project)
                .Single(i => i.Title == "File taxes")
                .Project?.Name);
        Assert.Single(CompletionsOf("File taxes"));
        Assert.Contains(
            import.Report,
            line => line.Kind == "updated"
                && line.Detail.EndsWith(
                    "notes and project from the export",
                    StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFinishedItemFromTheLog_KeepsTheOwnersNotesAndProject()
    {
        FinishedFromTheLog(Taxes, "File taxes", "2026-11-20T16:00:00Z");
        await using (var db = _database.NewContext())
        {
            db.Source = "web";
            var item = db.Items.Single(i => i.Title == "File taxes");
            item.Notes = "Mine";
            var elsewhere = new Project("Elsewhere");
            db.Projects.Add(elsewhere);
            item.Project = elsewhere;
            await db.SaveChangesAsync();
        }

        Completed(Taxes, "2026-11-20T16:00:00.000000Z", "File taxes");
        ExportTask(
            Taxes,
            "File taxes",
            completed: false,
            description: "Forms in the blue folder",
            section: Section);

        await ImportAsync();

        await using var check = _database.NewContext();
        var kept = check.Items.Include(i => i.Project)
            .Single(i => i.Title == "File taxes");
        Assert.Equal("Mine", kept.Notes);
        Assert.Equal("Elsewhere", kept.Project?.Name);
    }

    [Fact]
    public async Task AfterATakeBack_ARepeatOfWhatStands_StillCountsOnce()
    {
        object Day(int day) => new
        {
            is_recurring = true,
            completed_due_date_local = $"2026-11-{day:00}T00:00:00",
        };

        Completed(Plants, "2026-11-20T15:00:00.000000Z", extra: Day(13));
        Completed(Plants, "2026-11-20T15:00:05.000000Z", extra: Day(20));
        Event("uncompleted", Plants, "2026-11-20T15:00:10.000000Z",
            "Water plants");
        Completed(Plants, "2026-11-20T15:00:15.000000Z", extra: Day(13));

        var (_, import) = await ImportAsync();

        Assert.Equal(
            [new DateOnly(2026, 11, 13)],
            CompletionsOf("Water plants").Select(c => c.OccurrenceDate));
        Assert.Equal(1, import.Counts.Undone);
        Assert.Equal(1, import.Counts.Collapsed);
    }

    [Fact]
    public async Task ACompletedTaskWithNoEventNearItsDate_GetsOneCompletion()
    {
        ExportTask(
            Taxes,
            "File taxes",
            completed: true,
            dateCompleted: "2026-04-10T16:00:00Z",
            due: "2026-04-15");
        Completed(Taxes, "2025-04-12T16:00:00.000000Z", "File taxes");

        // An event within a day of its date stands for it.
        ExportTask(
            "s1h2e3d4c5l6e7a8",
            "Clean shed",
            completed: true,
            dateCompleted: "2026-05-02T08:00:00Z");
        Completed("s1h2e3d4c5l6e7a8", "2026-05-01T20:00:00.000000Z",
            "Clean shed");

        var (_, import) = await ImportAsync();

        var taxes = CompletionsOf("File taxes");
        Assert.Equal(
            [Utc("2025-04-12T16:00:00Z"), Utc("2026-04-10T16:00:00Z")],
            taxes.Select(c => c.CompletedAt));
        Assert.Equal(new DateOnly(2026, 4, 15), taxes[1].DueDate);
        Assert.Equal(
            Utc("2026-04-10T16:00:00Z"),
            ItemCalled("File taxes").CompletedAt);
        Assert.Single(CompletionsOf("Clean shed"));
        Assert.Equal(1, import.Counts.FromTasks);
    }

    [Fact]
    public async Task CompletionsUnderALostId_AreToldApartByTitle()
    {
        Completed(Lost, "2018-03-01T12:00:00.000000Z", "Sweep porch");
        Completed(Lost, "2018-03-08T12:00:00.000000Z", "sweep porch ");
        Completed(Lost, "2018-03-02T12:00:00.000000Z", "Call bank");

        // A lost id is never matched to a link, even one of that id.
        await using (var db = _database.NewContext())
        {
            db.TodoistLinks.Add(new TodoistLink(
                TodoistKinds.Item,
                Lost,
                db.Items.Single().Id,
                "{}"));
            await db.SaveChangesAsync();
        }

        var (_, import) = await ImportAsync();

        Assert.Equal(2, CompletionsOf("sweep porch").Count);
        Assert.Single(CompletionsOf("Call bank"));
        Assert.Empty(CompletionsOf("Water plants"));
        Assert.Equal(2, import.Counts.ItemsCreated);
        Assert.Contains(
            import.Report,
            l => l.TodoistId == TodoistHistory.ByTitle + "sweep porch");
    }

    [Fact]
    public async Task ImportingAgain_AddsNothing()
    {
        Completed(Plants, "2026-11-06T15:00:00.000000Z");
        ExportTask(
            Taxes,
            "File taxes",
            completed: true,
            dateCompleted: "2026-04-10T16:00:00Z");
        Completed(Lost, "2018-03-01T12:00:00.000000Z", "Sweep porch");

        await ImportAsync();
        var (change, import) = await ImportAsync();

        Assert.Null(change);
        Assert.Equal(0, import.Counts.Recorded);
        Assert.Equal(0, import.Counts.ItemsCreated);
        Assert.Equal(3, import.Counts.AlreadyThere);
        Assert.Equal(
            3L,
            _database.Scalar("SELECT COUNT(*) FROM \"Completions\""));
        Assert.Equal(
            3L,
            _database.Scalar("SELECT COUNT(*) FROM \"Items\""));
    }

    [Fact]
    public async Task ACompletionTheStateImportMade_IsNotRecordedTwice()
    {
        // The state import completed a task gone from Todoist at the
        // time Todoist gave, which the event has to the microsecond.
        await using (var db = _database.NewContext())
        {
            var plants = db.Items.Single();
            plants.StopRepeating();
            plants.Complete(Utc("2026-11-06T15:00:00Z"), Chicago);
            await db.SaveChangesAsync();
        }

        Completed(Plants, "2026-11-06T15:00:00.250000Z");
        Completed(Plants, "2026-10-30T15:00:00.000000Z");

        var (_, import) = await ImportAsync();

        Assert.Equal(2, CompletionsOf("Water plants").Count);
        Assert.Equal(1, import.Counts.AlreadyThere);
        Assert.Equal(1, import.Counts.Recorded);
    }

    [Fact]
    public async Task UndoingTheImport_TakesItAllBack()
    {
        Completed(Plants, "2026-11-06T15:00:00.000000Z");
        ExportTask(
            Taxes,
            "File taxes",
            completed: true,
            dateCompleted: "2026-04-10T16:00:00Z");

        var (change, _) = await ImportAsync();
        await using (var undo = _database.NewContext())
        {
            await undo.UndoAsync(change!.Id);
        }

        Assert.Equal(
            0L,
            _database.Scalar("SELECT COUNT(*) FROM \"Completions\""));
        Assert.Equal(
            1L,
            _database.Scalar(
                "SELECT COUNT(*) FROM \"Items\" WHERE \"DeletedAt\" IS NULL"));
        Assert.Equal(
            2L,
            _database.Scalar("SELECT COUNT(*) FROM \"TodoistLinks\""));

        // ...and importing again brings it back.
        var (again, import) = await ImportAsync();
        Assert.NotNull(again);
        Assert.Equal(2, import.Counts.Recorded);
    }

    [Fact]
    public async Task AnOpenTaskNotInNudge_IsKeptAsAFinishedItem_AndSaysSo()
    {
        ExportTask("o1p2e3n4t5a6s7k8", "Mend fence", completed: false);
        Completed("o1p2e3n4t5a6s7k8", "2026-09-01T12:00:00.000000Z",
            "Mend fence");

        var (_, import) = await ImportAsync();

        Assert.True(ItemCalled("Mend fence").IsCompleted);
        Assert.Contains(
            import.Report,
            l => l.Kind == "created"
                && l.Detail.StartsWith(
                    "open in the export but not in Nudge",
                    StringComparison.Ordinal));
    }

    [Fact]
    public async Task OtherEvents_AreIgnored()
    {
        Event("added", Plants, "2026-11-01T12:00:00.000000Z", "Water plants");
        Event("updated", Plants, "2026-11-02T12:00:00.000000Z", "Water plants");
        Completed(Plants, "2026-11-06T15:00:00.000000Z");

        var (_, import) = await ImportAsync();

        Assert.Single(CompletionsOf("Water plants"));
        Assert.Equal(1, import.Counts.Events);
    }

    [Fact]
    public async Task ADueTimeInUtc_FallsOnTheOwnersDay()
    {
        // 02:00 UTC on 3 November is the evening of 2 November in
        // Chicago.
        ExportTask(
            Taxes,
            "File taxes",
            completed: true,
            dateCompleted: "2026-11-03T03:00:00Z",
            due: "2026-11-03T02:00:00Z");

        await ImportAsync();

        Assert.Equal(
            new DateOnly(2026, 11, 2),
            Assert.Single(CompletionsOf("File taxes")).DueDate);
        Assert.Equal(new DateOnly(2026, 11, 2), ItemCalled("File taxes").DueDate);
    }

    [Fact]
    public async Task AnOldEventsDueDate_IsUsedOnlyForATaskKnownNotToRepeat()
    {
        // Not in the export's tasks: it may have repeated, and its
        // due date then may be the next occurrence's.
        Completed("g1o2n3e4t5a6s7k8", "2019-04-12T16:00:00.000000Z",
            "Mow lawn", new { due_date = "2019-04-20T04:59:59.000000Z" });

        await ImportAsync();

        Assert.Null(Assert.Single(CompletionsOf("Mow lawn")).DueDate);
    }

    [Fact]
    public async Task MissingFields_DoNotStopTheImport()
    {
        _activities.Add(
            """
            {"event_date": "2018-03-01T12:00:00.000000Z",
             "event_type": "completed", "object_type": "item",
             "object_id": null, "extra_data": null}
            """);
        _tasks.Add("""{"id": null, "content": "No id"}""");
        _tasks.Add(
            """
            {"id": "n1u2l3l4d5u6e7x8", "content": "Oil hinges",
             "is_completed": true, "date_completed": null,
             "due": {"date": null, "is_recurring": false}}
            """);
        Completed("n1u2l3l4d5u6e7x8", "2026-05-01T20:00:00.000000Z",
            "Oil hinges");

        var (_, import) = await ImportAsync();

        Assert.Single(CompletionsOf("(untitled)"));
        Assert.Single(CompletionsOf("Oil hinges"));
        Assert.Equal(2, import.Counts.Recorded);
    }

    [Fact]
    public void EventIds_LargerThanAnyInteger_AreRead()
    {
        Completed(Plants, "2026-11-06T15:00:00.000000Z");
        Assert.Contains("\"id\":2116186855296047432305947599967229296", _activities[0]);
        using var zip = Zip();

        var export = TodoistExport.Read(zip);

        Assert.Equal(
            (37, "2116186855296047432305947599967229296"),
            export.Activities.Single().Order);
    }

    [Fact]
    public void AZipWithNoActivityLog_IsRefused()
    {
        ExportTask(Taxes, "File taxes", completed: true);
        using var zip = Zip(withActivities: false);

        Assert.Throws<InvalidDataException>(() => TodoistExport.Read(zip));
    }
}
