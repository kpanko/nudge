using Microsoft.EntityFrameworkCore;
using Nudge.Core;
using Nudge.Web.Data;
using Nudge.Web.Import;

namespace Nudge.Web.Tests.Import;

/// <summary>
/// The Todoist import, on invented data: what one import makes, and
/// what importing again does after changes on either side.
/// </summary>
public sealed class TodoistImportTests : IDisposable
{
    private static readonly DateTimeOffset Now =
        new(2031, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeZoneInfo Chicago =
        TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    private readonly TestDatabase _database = new();
    private readonly FakeTodoist _todoist = new(FakeTodoist.Account);

    public TodoistImportTests()
    {
        _database.Clock = new FixedClock(Now);
    }

    public void Dispose()
    {
        _database.Dispose();
    }

    private async Task<(Change? Change, List<TodoistReportLine> Report)>
        ImportAsync(
            string[]? waitingFor = null,
            string[]? someday = null)
    {
        await using var db = _database.NewContext();
        db.Source = ImportCommand.Source;
        var snapshot = await _todoist.SnapshotAsync(default);
        var gone = await TodoistImport.GoneTasksAsync(db, snapshot, default);
        var fates = await _todoist.FatesAsync(gone.Keys, Now, default);
        var import = new TodoistImport(
            db,
            new TodoistImportOptions(
                Chicago,
                Now,
                waitingFor ?? ["Waiting room"],
                someday ?? []));
        await import.RunAsync(snapshot, gone, fates, default);
        await db.SaveChangesAsync();
        return (db.LastChange, import.Report.ToList());
    }

    private void ChangeTask(
        string id,
        Func<TodoistTask, TodoistTask> change)
    {
        _todoist.Snapshot = _todoist.Snapshot with
        {
            Items = _todoist.Snapshot.Items
                .Select(t => t.Id == id ? change(t) : t)
                .ToList(),
        };
    }

    private void Change(
        string from,
        string to)
    {
        var json = FakeTodoist.Account;
        Assert.Contains(from, json, StringComparison.Ordinal);
        _todoist.Snapshot = TodoistSnapshot.Parse(
            json.Replace(from, to, StringComparison.Ordinal));
    }

    private Item Item(
        NudgeDbContext db,
        string title)
    {
        return db.Items.IgnoreQueryFilters().Single(i => i.Title == title);
    }

    [Fact]
    public async Task FirstImport_BuildsTheProjectTree()
    {
        await ImportAsync();

        await using var db = _database.NewContext();
        var projects = await db.Projects.ToListAsync();
        Assert.Equal(
            ["Beds", "Garden", "Home", "Spring", "Waiting room"],
            projects.Select(p => p.Name).Order().ToArray());
        string? Parent(string name) =>
            projects.Single(p => p.Name == name).Parent?.Name;
        Assert.Null(Parent("Home"));
        Assert.Equal("Home", Parent("Garden"));
        Assert.Equal("Garden", Parent("Beds"));
        Assert.Equal("Home", Parent("Spring"));
    }

    [Fact]
    public async Task FirstImport_MakesItemsWithTheirFields()
    {
        await using (var setup = _database.NewContext())
        {
            setup.Contexts.Add(new Context("PHONE"));
            await setup.SaveChangesAsync();
        }

        var (change, report) = await ImportAsync();

        Assert.NotNull(change);
        Assert.Equal(ImportCommand.Source, change.Source);
        await using var db = _database.NewContext();
        Assert.Equal(
            [
                "Buy stamps", "Call plumber", "Odd repeat",
                "Reply from Sam", "Seed list", "Water plants",
            ],
            db.Items.Select(i => i.Title).AsEnumerable().Order().ToArray());

        var stamps = Item(db, "Buy stamps");
        Assert.Equal(ItemState.Inbox, stamps.State);
        Assert.Null(stamps.Project);
        Assert.Equal(Priority.High, stamps.Priority);
        Assert.Equal("PHONE", Assert.Single(stamps.Contexts).Name);
        Assert.Equal(new DateOnly(2031, 3, 4), stamps.DueDate);
        Assert.Null(stamps.DueTime);
        Assert.Equal(
            ["PHONE", "errands"],
            db.Contexts.Select(c => c.Name).AsEnumerable()
                .Order(StringComparer.Ordinal).ToArray());

        var water = Item(db, "Water plants");
        Assert.Equal(ItemState.NextAction, water.State);
        Assert.Equal("Beds", water.Project?.Name);
        Assert.Equal(Priority.Medium, water.Priority);
        Assert.Equal(new DateOnly(2031, 3, 5), water.DueDate);
        Assert.Equal(new TimeOnly(7, 30), water.DueTime);
        Assert.NotNull(water.Recurrence);
        Assert.Equal(
            "FREQ=DAILY;INTERVAL=2",
            water.Recurrence.Rule.ToString());
        Assert.Equal(RecurrenceMode.FixedSchedule, water.Recurrence.Mode);
        Assert.Equal(new DateOnly(2031, 3, 5), water.OccurrenceDate);
        Assert.Equal(
            TimeSpan.FromMinutes(-30),
            Assert.Single(water.Reminders).Offset);

        var plumber = Item(db, "Call plumber");
        Assert.Equal("Spring", plumber.Project?.Name);
        Assert.Equal(Priority.Low, plumber.Priority);
        Assert.Equal("errands", Assert.Single(plumber.Contexts).Name);

        // 15:00 UTC is 09:00 in Chicago (CST) on 6 March 2031.
        Assert.Equal(new DateOnly(2031, 3, 6), plumber.DueDate);
        Assert.Equal(new TimeOnly(9, 0), plumber.DueTime);
        Assert.Equal(
            new DateTimeOffset(2031, 3, 6, 14, 0, 0, TimeSpan.Zero),
            Assert.Single(plumber.Reminders).At);
        Assert.Contains(
            report,
            l => l.TodoistId == "1002" && l.Detail.Contains("location"));

        var odd = Item(db, "Odd repeat");
        Assert.Null(odd.Recurrence);
        Assert.Equal(new DateOnly(2031, 3, 7), odd.DueDate);
        Assert.Contains("Repeats in Todoist: every 3rd workday", odd.Notes);
        Assert.Contains(
            report,
            l => l.Kind == "repeat" && l.TodoistId == "1003");

        var seeds = Item(db, "Seed list");
        Assert.Equal("Garden", seeds.Project?.Name);
        Assert.Equal(
            "Tomatoes first\n\n"
            + "Subtask of: Water plants\n\n"
            + "Comments from Todoist:\n"
            + "- 2031-02-01: Use the blue pots\n"
            + "- 2031-02-02:  [attachment: plan.pdf"
            + " https://example.com/plan.pdf]",
            seeds.Notes);
        Assert.Equal(30, seeds.Duration);
        Assert.Equal(new DateOnly(2031, 4, 1), seeds.Deadline);
        Assert.DoesNotContain(report, l => l.TodoistId == "1004"
            && l.Kind == "note");

        Assert.Equal(ItemState.WaitingFor, Item(db, "Reply from Sam").State);
        Assert.Contains(
            report,
            l => l.Kind == "skipped" && l.TodoistId == "1005");
    }

    [Fact]
    public async Task FirstImport_IsOneChangeFromTheImport()
    {
        var before = _database.Changes().Count;

        await ImportAsync();

        var change = Assert.Single(_database.Changes().Skip(before));
        Assert.Equal(ImportCommand.Source, change.Source);
    }

    [Fact]
    public async Task ImportingAgain_WithNothingChanged_ChangesNothing()
    {
        await ImportAsync();
        var dump = _database.Dump();
        var changes = _database.Changes().Count;

        var (change, report) = await ImportAsync();

        Assert.Null(change);
        Assert.Equal(changes, _database.Changes().Count);
        Assert.Equal(dump, _database.Dump());
        Assert.DoesNotContain(report, l => l.Kind is "created" or "updated");
        Assert.Empty(_todoist.LookedUp);
    }

    [Fact]
    public async Task ImportingAgain_BringsInTodoistsChanges_KeepsNudgesEdits()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Buy stamps").Title = "Buy 10 stamps";
            await edit.SaveChangesAsync();
        }

        Change(
            "\"content\": \"Buy stamps\", \"description\": \"\",\n"
            + "      \"project_id\": \"100\", \"section_id\": null,\n"
            + "      \"parent_id\": null, \"labels\": [\"phone\"],"
            + " \"priority\": 4,",
            "\"content\": \"Buy stamps today\", \"description\": \"\",\n"
            + "      \"project_id\": \"100\", \"section_id\": null,\n"
            + "      \"parent_id\": null, \"labels\": [\"phone\"],"
            + " \"priority\": 1,");
        var (change, report) = await ImportAsync();

        Assert.NotNull(change);
        await using var db = _database.NewContext();
        var stamps = Item(db, "Buy 10 stamps");
        Assert.Equal(Priority.None, stamps.Priority);
        Assert.Contains(
            report,
            l => l.Kind == "kept" && l.TodoistId == "1000"
                && l.Detail.Contains("title"));

        // Asked again, the same disagreement changes nothing more.
        var (again, _) = await ImportAsync();
        Assert.Null(again);
    }

    [Fact]
    public async Task ImportingAgain_FollowsARepeatingItemTodoistMovedOn()
    {
        await ImportAsync();

        Change(
            "\"date\": \"2031-03-05T07:30:00\"",
            "\"date\": \"2031-03-07T07:30:00\"");
        await ImportAsync();

        await using var db = _database.NewContext();
        var water = Item(db, "Water plants");
        Assert.Equal(new DateOnly(2031, 3, 7), water.DueDate);
        Assert.Equal(new TimeOnly(7, 30), water.DueTime);
        Assert.Equal(
            "FREQ=DAILY;INTERVAL=2",
            water.Recurrence?.Rule.ToString());

        // The rule's own day moved too, so completing it here goes
        // on to the occurrence after 7 March, as Todoist would.
        Assert.Equal(new DateOnly(2031, 3, 7), water.OccurrenceDate);
        water.Complete(
            new DateTimeOffset(2031, 3, 7, 18, 0, 0, TimeSpan.Zero),
            Chicago);
        Assert.Equal(new DateOnly(2031, 3, 9), water.DueDate);
    }

    [Fact]
    public async Task Import_APostponedOccurrenceKeepsItsPlaceInTheSeries()
    {
        // 3 March 2031 is a Monday; Todoist's task is due Friday 7th.
        Change("every 3rd workday", "every monday");

        await ImportAsync();

        await using var db = _database.NewContext();
        var item = Item(db, "Odd repeat");
        Assert.Equal("FREQ=WEEKLY;BYDAY=MO", item.Recurrence?.Rule.ToString());
        Assert.Equal(new DateOnly(2031, 3, 7), item.DueDate);
        Assert.Equal(new DateOnly(2031, 3, 3), item.OccurrenceDate);
        item.Complete(
            new DateTimeOffset(2031, 3, 7, 18, 0, 0, TimeSpan.Zero),
            Chicago);
        Assert.Equal(new DateOnly(2031, 3, 10), item.DueDate);
    }

    [Fact]
    public async Task Import_ARuleThatHasEndedIsLeftOut_AndStaysOut()
    {
        Change("every 3rd workday", "every day until 2031-03-02");

        var (_, report) = await ImportAsync();

        await using (var db = _database.NewContext())
        {
            var item = Item(db, "Odd repeat");
            Assert.Null(item.Recurrence);
            Assert.Equal(new DateOnly(2031, 3, 7), item.DueDate);
            Assert.Contains("Repeats in Todoist: every day until", item.Notes);
        }

        Assert.Contains(
            report,
            l => l.Kind == "repeat" && l.TodoistId == "1003");
        var (again, _) = await ImportAsync();
        Assert.Null(again);
    }

    [Fact]
    public async Task ImportingAgain_AfterAContextIsDeleted_TouchesNoItem()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            edit.Contexts.Single(c => c.Name == "errands").Delete(Now);
            await edit.SaveChangesAsync();
        }

        var (change, report) = await ImportAsync();

        // Only the import's own record of what it wrote is brought up
        // to date; no item changes, and the items keep their link to
        // the deleted context, so undoing the deletion still works.
        Assert.NotNull(change);
        Assert.All(
            change.Entries,
            e => Assert.Equal("TodoistLinks", e.TableName));
        Assert.Contains(
            report,
            l => l.Kind == "left" && l.What == TodoistKinds.Label);
        Assert.Equal(
            1L,
            _database.Scalar(
                "SELECT COUNT(*) FROM ItemContexts ic"
                + " JOIN Contexts c ON c.Id = ic.ContextId"
                + " WHERE c.Name = 'errands'"));

        var (again, _) = await ImportAsync();
        Assert.Null(again);
    }

    [Fact]
    public async Task ImportingAgain_KeepsTheDateOfARuleEditedHere()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Water plants").Repeat(
                Core.RecurrenceRule.Parse("FREQ=DAILY;INTERVAL=3"),
                RecurrenceMode.FixedSchedule,
                new DateOnly(2031, 3, 5));
            await edit.SaveChangesAsync();
        }

        _todoist.Snapshot = _todoist.Snapshot with
        {
            Items = _todoist.Snapshot.Items
                .Select(t => t.Id == "1001" ? t with { Due = null } : t)
                .ToList(),
        };
        var (_, report) = await ImportAsync();

        await using var db = _database.NewContext();
        var water = Item(db, "Water plants");
        Assert.Equal(new DateOnly(2031, 3, 5), water.DueDate);
        Assert.Equal(
            "FREQ=DAILY;INTERVAL=3",
            water.Recurrence?.Rule.ToString());
        Assert.Contains(
            report,
            l => l.Kind == "kept" && l.TodoistId == "1001");
    }

    [Fact]
    public async Task ImportingAgain_AfterUndo_MakesEverythingAgain()
    {
        var (change, _) = await ImportAsync();
        await using (var undo = _database.NewContext())
        {
            await undo.UndoAsync(change!.Id);
        }

        await using (var empty = _database.NewContext())
        {
            Assert.Empty(empty.Items);
            Assert.Empty(empty.TodoistLinks);
        }

        await ImportAsync();

        await using var db = _database.NewContext();
        Assert.Equal(6, await db.Items.CountAsync());
        Assert.Equal(5, await db.Projects.CountAsync());
    }

    [Fact]
    public async Task ImportingAgain_FinishesWhatWasFinishedInTodoist()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Call plumber").Notes = "Ask about the boiler";
            await edit.SaveChangesAsync();
        }

        var completedAt = new DateTimeOffset(
            2031, 3, 2, 8, 0, 0, TimeSpan.Zero);
        _todoist.Snapshot = _todoist.Snapshot with
        {
            Items = _todoist.Snapshot.Items
                .Where(t => t.Id is not ("1000" or "1001" or "1002"
                    or "1003" or "1006"))
                .ToList(),
        };
        _todoist.Fates["1000"] = new(TodoistTaskFate.Completed, completedAt);
        _todoist.Fates["1001"] = new(TodoistTaskFate.Completed, completedAt);
        _todoist.Fates["1002"] = new(TodoistTaskFate.Deleted);
        _todoist.Fates["1003"] = new(TodoistTaskFate.Deleted);

        var (_, report) = await ImportAsync();

        await using var db = _database.NewContext();
        var stamps = Item(db, "Buy stamps");
        Assert.Equal(completedAt, stamps.CompletedAt);
        Assert.Single(
            db.Completions.Where(c => c.ItemId == stamps.Id));

        // A repeating task gone from Todoist has ended there.
        var water = Item(db, "Water plants");
        Assert.Equal(completedAt, water.CompletedAt);
        Assert.Null(water.Recurrence);

        Assert.True(Item(db, "Odd repeat").IsDeleted);

        // Changed here: left alone, and said.
        Assert.False(Item(db, "Call plumber").IsDeleted);
        Assert.Contains(
            report,
            l => l.Kind == "gone" && l.TodoistId == "1002");

        // Todoist did not say: left alone, and said.
        Assert.False(Item(db, "Reply from Sam").IsCompleted);
        Assert.False(Item(db, "Reply from Sam").IsDeleted);
        Assert.Contains(
            report,
            l => l.Kind == "gone" && l.TodoistId == "1006");
    }

    [Fact]
    public async Task ImportingAgain_LeavesAloneWhatWasFinishedInNudge()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Buy stamps").Complete(Now, Chicago);
            Item(edit, "Odd repeat").Delete(Now);
            await edit.SaveChangesAsync();
        }

        Change("\"priority\": 4", "\"priority\": 2");
        var (change, _) = await ImportAsync();

        Assert.Null(change);
    }

    [Fact]
    public async Task Import_TakesOverAProjectOfTheSameName()
    {
        Guid home;
        await using (var setup = _database.NewContext())
        {
            var project = new Project("home");
            setup.Projects.Add(project);
            await setup.SaveChangesAsync();
            home = project.Id;
        }

        await ImportAsync();

        await using var db = _database.NewContext();
        var projects = await db.Projects.ToListAsync();
        Assert.Single(projects, p => p.Name.Equals(
            "home",
            StringComparison.OrdinalIgnoreCase));
        Assert.Equal(
            home,
            projects.Single(p => p.Name == "Garden").Parent?.Id);

        // Its name in Nudge stays as it was, now and next time.
        Assert.Equal("home", projects.Single(p => p.Id == home).Name);
        var (again, _) = await ImportAsync();
        Assert.Null(again);
    }

    [Fact]
    public async Task Import_PlacesNamedProjectsAndLabelsOnLists()
    {
        await ImportAsync(waitingFor: ["ERRANDS"], someday: ["garden"]);

        await using var db = _database.NewContext();
        Assert.Equal(ItemState.WaitingFor, Item(db, "Call plumber").State);
        Assert.Equal(ItemState.Someday, Item(db, "Seed list").State);
        Assert.Equal(ItemState.NextAction, Item(db, "Reply from Sam").State);

        // The inbox stays the inbox.
        Assert.Equal(ItemState.Inbox, Item(db, "Buy stamps").State);
    }

    [Fact]
    public async Task Import_ALabelNamedForAListMovesAnInboxTaskToo()
    {
        await ImportAsync(waitingFor: ["Phone"]);

        await using var db = _database.NewContext();
        Assert.Equal(ItemState.WaitingFor, Item(db, "Buy stamps").State);
        Assert.Null(Item(db, "Buy stamps").Project);
    }

    [Fact]
    public async Task Import_RunsOnce()
    {
        await using var db = _database.NewContext();
        var snapshot = await _todoist.SnapshotAsync(default);
        var import = new TodoistImport(
            db,
            new TodoistImportOptions(Chicago, Now, [], []));
        await import.RunAsync(
            snapshot,
            new Dictionary<string, Guid>(),
            new Dictionary<string, TodoistFate>(),
            default);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => import.RunAsync(
                snapshot,
                new Dictionary<string, Guid>(),
                new Dictionary<string, TodoistFate>(),
                default));
    }

    [Fact]
    public async Task Import_KeepsASectionApartFromAProjectWithItsId()
    {
        // Todoist ids are not unique across kinds: the section takes
        // the id of the project Beds.
        _todoist.Snapshot = _todoist.Snapshot with
        {
            Sections = _todoist.Snapshot.Sections
                .Select(s => s with { Id = "202" })
                .ToList(),
        };
        ChangeTask("1002", t => t with { SectionId = "202" });

        await ImportAsync();

        await using var db = _database.NewContext();
        Assert.Equal("Beds", Item(db, "Water plants").Project?.Name);
        Assert.Equal("Spring", Item(db, "Call plumber").Project?.Name);
        var projects = await db.Projects.ToListAsync();
        Assert.Equal(
            "Garden",
            projects.Single(p => p.Name == "Beds").Parent?.Name);
    }

    [Fact]
    public async Task ImportingAgain_ALabelRenamedInTodoistRenamesItsContext()
    {
        await ImportAsync();
        Guid errands;
        await using (var before = _database.NewContext())
        {
            errands = before.Contexts.Single(c => c.Name == "errands").Id;
        }

        _todoist.Snapshot = _todoist.Snapshot with
        {
            Labels = _todoist.Snapshot.Labels
                .Select(l => l.Id == "601" ? l with { Name = "Chores" } : l)
                .ToList(),
        };
        ChangeTask("1002", t => t with { Labels = ["Chores"] });
        var (change, report) = await ImportAsync();

        Assert.NotNull(change);
        await using var db = _database.NewContext();
        Assert.Equal(2, await db.Contexts.CountAsync());
        Assert.Equal("Chores", db.Contexts.Single(c => c.Id == errands).Name);
        Assert.Equal(
            errands,
            Assert.Single(Item(db, "Call plumber").Contexts).Id);
        Assert.Contains(
            report,
            l => l.Kind == "updated" && l.TodoistId == "601");

        var (again, _) = await ImportAsync();
        Assert.Null(again);
    }

    [Fact]
    public async Task ImportingAgain_ANewLabelWithARenamedLabelsOldName()
    {
        await ImportAsync();
        Guid phone;
        await using (var before = _database.NewContext())
        {
            phone = before.Contexts.Single(c => c.Name == "Phone").Id;
        }

        // Label 600 is renamed Calls, and a new label takes the name
        // Phone; Todoist lists the new one first.
        _todoist.Snapshot = _todoist.Snapshot with
        {
            Labels = _todoist.Snapshot.Labels
                .Select(l => l.Id == "600" ? l with { Name = "Calls" } : l)
                .Prepend(new TodoistLabel { Id = "602", Name = "Phone" })
                .ToList(),
        };
        await ImportAsync();

        await using var db = _database.NewContext();
        Assert.Equal("Calls", db.Contexts.Single(c => c.Id == phone).Name);
        var stamps = Assert.Single(Item(db, "Buy stamps").Contexts);
        Assert.Equal("Phone", stamps.Name);
        Assert.NotEqual(phone, stamps.Id);
        Assert.Equal(3, await db.Contexts.CountAsync());
    }

    [Fact]
    public async Task ImportingAgain_ALabelGoneFromTodoistsListKeepsItsLink()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            edit.Contexts.Single(c => c.Name == "errands").Delete(Now);
            await edit.SaveChangesAsync();
        }

        // Deleted in Todoist, but still on a task.
        _todoist.Snapshot = _todoist.Snapshot with
        {
            Labels = _todoist.Snapshot.Labels
                .Where(l => l.Id != "601")
                .ToList(),
        };
        var (_, report) = await ImportAsync();

        await using var db = _database.NewContext();
        Assert.DoesNotContain(db.Contexts, c => c.Name == "errands");
        Assert.Contains(
            report,
            l => l.Kind == "left" && l.TodoistId == "601");
    }

    [Fact]
    public async Task ImportingAgain_KeepsADueDateClearedHere_OverANewRule()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Buy stamps").ClearDue();
            await edit.SaveChangesAsync();
        }

        ChangeTask(
            "1000",
            t => t with
            {
                Due = t.Due! with { IsRecurring = true, String = "every day" },
            });
        var (_, report) = await ImportAsync();

        await using (var db = _database.NewContext())
        {
            var stamps = Item(db, "Buy stamps");
            Assert.Null(stamps.DueDate);
            Assert.Null(stamps.Recurrence);
        }

        Assert.Contains(
            report,
            l => l.Kind == "kept" && l.TodoistId == "1000"
                && l.Detail.Contains("repeat rule"));

        // Still different, so said again; nothing is written.
        var (again, said) = await ImportAsync();
        Assert.Null(again);
        Assert.Contains(
            said,
            l => l.Kind == "kept" && l.TodoistId == "1000"
                && l.Detail.Contains("repeat rule"));
    }

    [Fact]
    public async Task ImportingAgain_ADueDateThatCannotBeDroppedIsReported()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Water plants").Repeat(
                Core.RecurrenceRule.Parse("FREQ=DAILY;INTERVAL=3"),
                RecurrenceMode.FixedSchedule,
                new DateOnly(2031, 3, 5));
            await edit.SaveChangesAsync();
        }

        ChangeTask("1001", t => t with { Due = null });
        await ImportAsync();
        var (again, report) = await ImportAsync();

        Assert.Null(again);
        Assert.Contains(
            report,
            l => l.Kind == "kept" && l.TodoistId == "1001"
                && l.Detail.Contains("must have one"));
    }

    [Fact]
    public async Task ImportingAgain_ARelativeReminderNeedsADateHere()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Buy stamps").ClearDue();
            await edit.SaveChangesAsync();
        }

        _todoist.Snapshot = _todoist.Snapshot with
        {
            Reminders = _todoist.Snapshot.Reminders
                .Append(_todoist.Snapshot.Reminders.Single(r => r.Id == "700")
                    with { Id = "703", ItemId = "1000" })
                .ToList(),
        };
        var (_, report) = await ImportAsync();

        await using var db = _database.NewContext();
        Assert.Empty(Item(db, "Buy stamps").Reminders);
        Assert.Contains(
            report,
            l => l.Kind == "kept" && l.TodoistId == "1000"
                && l.Detail.Contains("reminder"));
    }

    [Fact]
    public async Task ImportingAgain_KeepsAGoneItemDeferredHere()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Buy stamps").DeferUntil = new DateOnly(2031, 3, 3);
            await edit.SaveChangesAsync();
        }

        _todoist.Snapshot = _todoist.Snapshot with
        {
            Items = _todoist.Snapshot.Items
                .Where(t => t.Id != "1000")
                .ToList(),
        };
        _todoist.Fates["1000"] = new(TodoistTaskFate.Deleted);
        var (_, report) = await ImportAsync();

        await using var db = _database.NewContext();
        Assert.False(Item(db, "Buy stamps").IsDeleted);
        Assert.Contains(
            report,
            l => l.Kind == "gone" && l.TodoistId == "1000"
                && l.Detail.Contains("defer"));
    }

    [Fact]
    public async Task Import_DoesNotGiveAFateToAnItemLinkedSinceTodoistWasAsked()
    {
        var (first, _) = await ImportAsync();

        // A second import asks Todoist about a task gone since...
        var open = _todoist.Snapshot;
        var stale = open with
        {
            Items = open.Items.Where(t => t.Id != "1000").ToList(),
        };
        Dictionary<string, Guid> asked;
        await using (var db = _database.NewContext())
        {
            asked = await TodoistImport.GoneTasksAsync(db, stale, default);
        }

        var fates = new Dictionary<string, TodoistFate>
        {
            ["1000"] = new(TodoistTaskFate.Completed, Now),
        };

        // ...and meanwhile the first import is undone and run again.
        await using (var undo = _database.NewContext())
        {
            await undo.UndoAsync(first!.Id);
        }

        await ImportAsync();

        await using (var db = _database.NewContext())
        {
            db.Source = ImportCommand.Source;
            var import = new TodoistImport(
                db,
                new TodoistImportOptions(Chicago, Now, ["Waiting room"], []));
            await import.RunAsync(stale, asked, fates, default);
            await db.SaveChangesAsync();
            Assert.Contains(
                import.Report,
                l => l.Kind == "gone" && l.TodoistId == "1000"
                    && l.Detail.Contains("imported again"));
        }

        await using var check = _database.NewContext();
        var stamps = check.Items.Single(i => i.Title == "Buy stamps");
        Assert.False(stamps.IsCompleted);
    }

    [Fact]
    public async Task ImportingAgain_KeepsADueTimeSetHereToTheSecond()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Call plumber").SetDue(
                new DateOnly(2031, 3, 6),
                new TimeOnly(9, 0, 30));
            await edit.SaveChangesAsync();
        }

        Change("2031-03-06T15:00:00Z", "2031-03-06T16:00:00Z");
        var (_, report) = await ImportAsync();

        await using var db = _database.NewContext();
        Assert.Equal(new TimeOnly(9, 0, 30), Item(db, "Call plumber").DueTime);
        Assert.Contains(
            report,
            l => l.Kind == "kept" && l.TodoistId == "1002"
                && l.Detail.Contains("due"));
    }

    private void AddNoRescheduleLabel()
    {
        _todoist.Snapshot = _todoist.Snapshot with
        {
            Labels =
            [
                .. _todoist.Snapshot.Labels,
                new TodoistLabel { Id = "602", Name = "no_reschedule" },
            ],
        };
    }

    [Fact]
    public async Task Import_TheNoRescheduleLabelMarksTheItem_NotAContext()
    {
        AddNoRescheduleLabel();
        ChangeTask(
            "1002",
            t => t with { Labels = ["errands", "No_Reschedule"] });

        var (_, report) = await ImportAsync();

        await using var db = _database.NewContext();
        var plumber = Item(db, "Call plumber");
        Assert.True(plumber.DoNotAutoReschedule);
        Assert.Equal("errands", Assert.Single(plumber.Contexts).Name);
        Assert.False(Item(db, "Buy stamps").DoNotAutoReschedule);
        Assert.Equal(
            ["Phone", "errands"],
            db.Contexts.Select(c => c.Name).AsEnumerable()
                .Order(StringComparer.Ordinal).ToArray());
        Assert.Single(
            report,
            l => l.Kind == "note" && l.What == TodoistKinds.Label);
        Assert.Contains(
            report,
            l => l.Kind == "note" && l.TodoistId == "602");

        var (again, _) = await ImportAsync();
        Assert.Null(again);
    }

    [Fact]
    public async Task Import_TheNoRescheduleLabelOnATaskOnlyIsNotAContext()
    {
        // A label shared by someone else is on the task but not in
        // the owner's list.
        ChangeTask(
            "1000",
            t => t with { Labels = ["phone", "no_reschedule"] });

        var (_, report) = await ImportAsync();

        Assert.Single(
            report,
            l => l.Kind == "note" && l.What == TodoistKinds.Label
                && l.Name == "no_reschedule");
        await using var db = _database.NewContext();
        Assert.True(Item(db, "Buy stamps").DoNotAutoReschedule);
        Assert.DoesNotContain(
            db.Contexts.AsEnumerable(),
            c => c.Name.Equals(
                "no_reschedule",
                StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ImportingAgain_FollowsNoReschedule_KeepsAFlagSetHere()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Buy stamps").DoNotAutoReschedule = true;
            await edit.SaveChangesAsync();
        }

        AddNoRescheduleLabel();
        ChangeTask(
            "1002",
            t => t with { Labels = ["errands", "no_reschedule"] });
        var (change, _) = await ImportAsync();

        Assert.NotNull(change);
        await using (var db = _database.NewContext())
        {
            Assert.True(Item(db, "Call plumber").DoNotAutoReschedule);
            Assert.True(Item(db, "Buy stamps").DoNotAutoReschedule);
        }

        ChangeTask("1002", t => t with { Labels = ["errands"] });
        await ImportAsync();

        await using (var db = _database.NewContext())
        {
            Assert.False(Item(db, "Call plumber").DoNotAutoReschedule);
            Assert.True(Item(db, "Buy stamps").DoNotAutoReschedule);
        }
    }

    [Fact]
    public async Task ImportingAgain_OverLinksWithoutTheFlag_KeepsOneSetHere()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            // Links written before the import knew the flag.
            foreach (var link in edit.TodoistLinks)
            {
                link.Imported = link.Imported.Replace(
                    "\"noreschedule\":\"false\",",
                    "",
                    StringComparison.Ordinal);
            }

            Item(edit, "Buy stamps").DoNotAutoReschedule = true;
            await edit.SaveChangesAsync();
        }

        AddNoRescheduleLabel();
        ChangeTask(
            "1002",
            t => t with { Labels = ["errands", "no_reschedule"] });
        var (_, report) = await ImportAsync();

        Assert.Single(
            report,
            l => l.Kind == "note" && l.What == TodoistKinds.Label
                && l.Name == "no_reschedule");
        await using var db = _database.NewContext();
        Assert.True(Item(db, "Buy stamps").DoNotAutoReschedule);
        Assert.True(Item(db, "Call plumber").DoNotAutoReschedule);
        Assert.DoesNotContain(
            db.TodoistLinks.AsEnumerable(),
            l => l.Kind == TodoistKinds.Item
                && !l.Imported.Contains(
                    "noreschedule",
                    StringComparison.Ordinal));
    }

    [Fact]
    public async Task Duration_InDays_IsMinutes_AndTooLongIsLeftOut()
    {
        ChangeTask(
            "1000",
            t => t with { Duration = new TodoistDuration
            {
                Amount = 2,
                Unit = "day",
            } });
        ChangeTask(
            "1002",
            t => t with { Duration = new TodoistDuration
            {
                Amount = 8,
                Unit = "day",
            } });
        var (_, report) = await ImportAsync();

        await using var db = _database.NewContext();
        Assert.Equal(2 * 24 * 60, Item(db, "Buy stamps").Duration);
        Assert.Null(Item(db, "Call plumber").Duration);
        Assert.Contains(
            report,
            l => l.TodoistId == "1000" && l.Kind == "note"
                && l.Detail.Contains("2880 minutes"));
        Assert.Contains(
            report,
            l => l.TodoistId == "1002" && l.Kind == "note"
                && l.Detail.Contains("left out"));
    }

    [Fact]
    public async Task ImportingAgain_FollowsDurationAndDeadline_KeepsEdits()
    {
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            Item(edit, "Seed list").Deadline = new DateOnly(2031, 5, 1);
            await edit.SaveChangesAsync();
        }

        ChangeTask(
            "1004",
            t => t with
            {
                Duration = new TodoistDuration
                {
                    Amount = 45,
                    Unit = "minute",
                },
                Deadline = new TodoistDeadline { Date = "2031-04-15" },
            });
        ChangeTask(
            "1000",
            t => t with { Deadline = new TodoistDeadline
            {
                Date = "2031-03-20",
            } });
        var (change, report) = await ImportAsync();

        Assert.NotNull(change);
        await using (var db = _database.NewContext())
        {
            var seeds = Item(db, "Seed list");
            Assert.Equal(45, seeds.Duration);
            Assert.Equal(new DateOnly(2031, 5, 1), seeds.Deadline);
            Assert.Equal(
                new DateOnly(2031, 3, 20),
                Item(db, "Buy stamps").Deadline);
        }

        Assert.Contains(
            report,
            l => l.Kind == "kept" && l.TodoistId == "1004"
                && l.Detail.Contains("deadline"));

        // Cleared in Todoist, cleared here.
        ChangeTask("1004", t => t with { Duration = null });
        await ImportAsync();
        await using (var db = _database.NewContext())
        {
            Assert.Null(Item(db, "Seed list").Duration);
        }

        var (again, _) = await ImportAsync();
        Assert.Null(again);
    }

    [Fact]
    public async Task ImportingAgain_OverOldLinks_MovesTheDeadlineOutOfNotes()
    {
        await ImportAsync();
        const string line = "Deadline in Todoist: 2031-04-01";
        await using (var edit = _database.NewContext())
        {
            // As an import before Nudge had deadlines left it.
            var link = edit.TodoistLinks.Single(
                l => l.Kind == TodoistKinds.Item && l.TodoistId == "1004");
            var seeds = Item(edit, "Seed list");
            var notes = seeds.Notes.Replace(
                "Subtask of: Water plants\n\n",
                "Subtask of: Water plants\n\n" + line + "\n\n",
                StringComparison.Ordinal);
            var old = System.Text.Json.Nodes.JsonNode.Parse(link.Imported)!
                .AsObject();
            old.Remove("duration");
            old.Remove("deadline");
            old["notes"] = notes;
            link.Imported = old.ToJsonString();
            seeds.Notes = notes + "\n\nMy own note";
            seeds.Duration = null;
            seeds.Deadline = null;
            await edit.SaveChangesAsync();
        }

        var (_, report) = await ImportAsync();

        await using var db = _database.NewContext();
        var item = Item(db, "Seed list");
        Assert.Equal(new DateOnly(2031, 4, 1), item.Deadline);
        Assert.Equal(30, item.Duration);
        Assert.DoesNotContain(line, item.Notes, StringComparison.Ordinal);
        Assert.StartsWith(
            "Tomatoes first\n\nSubtask of: Water plants\n\nComments",
            item.Notes,
            StringComparison.Ordinal);
        Assert.EndsWith(
            "\n\nMy own note",
            item.Notes,
            StringComparison.Ordinal);
        Assert.Contains(
            report,
            l => l.Kind == "updated" && l.TodoistId == "1004"
                && l.Detail.Contains("notes"));

        // The link forgets the line too: no conflict is seen later.
        var (again, next) = await ImportAsync();
        Assert.Null(again);
        Assert.DoesNotContain(next, l => l.TodoistId == "1004");
    }

    [Fact]
    public async Task ImportingAgain_ADescriptionLikeTheOldLine_IsKept()
    {
        // Todoist's own description, on a link made since Nudge has
        // deadlines: not the line older imports wrote.
        const string line = "Deadline in Todoist: 2031-04-01";
        ChangeTask("1004", t => t with { Description = line });
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            var seeds = Item(edit, "Seed list");
            seeds.Notes += "\n\nMy own note";
            await edit.SaveChangesAsync();
        }

        ChangeTask("1004", t => t with { Description = "Bring permit" });
        await ImportAsync();

        await using var db = _database.NewContext();
        var item = Item(db, "Seed list");
        Assert.Contains(line, item.Notes, StringComparison.Ordinal);
        Assert.EndsWith(
            "\n\nMy own note",
            item.Notes,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImportingAgain_OverOldLinks_ADescriptionLikeTheLine_IsKept()
    {
        // An old link whose task's own description begins like the
        // line older imports wrote, and is not that line.
        const string own = "Deadline in Todoist: check permit";
        ChangeTask("1004", t => t with { Description = own });
        await ImportAsync();
        await using (var edit = _database.NewContext())
        {
            var link = edit.TodoistLinks.Single(
                l => l.Kind == TodoistKinds.Item && l.TodoistId == "1004");
            var old = System.Text.Json.Nodes.JsonNode.Parse(link.Imported)!
                .AsObject();
            old.Remove("duration");
            old.Remove("deadline");
            link.Imported = old.ToJsonString();
            var seeds = Item(edit, "Seed list");
            seeds.Notes += "\n\nMy own note";
            await edit.SaveChangesAsync();
        }

        ChangeTask("1004", t => t with { Description = "Bring permit" });
        await ImportAsync();

        await using var db = _database.NewContext();
        var item = Item(db, "Seed list");
        Assert.StartsWith(own, item.Notes, StringComparison.Ordinal);
        Assert.EndsWith(
            "\n\nMy own note",
            item.Notes,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeadlineThatCannotBeRead_StaysInTheNotes()
    {
        ChangeTask(
            "1004",
            t => t with { Deadline = new TodoistDeadline
            {
                Date = "next spring",
            } });
        var (_, report) = await ImportAsync();
        var (again, _) = await ImportAsync();

        Assert.Contains(
            report,
            l => l.TodoistId == "1004" && l.Kind == "note"
                && l.Detail.Contains("not understood"));
        Assert.Null(again);
        await using var db = _database.NewContext();
        var seeds = Item(db, "Seed list");
        Assert.Null(seeds.Deadline);
        Assert.Contains(
            "Deadline in Todoist: next spring",
            seeds.Notes,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImportingAgain_OverOldLinks_UneditedNotesLoseTheLine()
    {
        await ImportAsync();
        const string line = "Deadline in Todoist: 2031-04-01";
        await using (var edit = _database.NewContext())
        {
            var link = edit.TodoistLinks.Single(
                l => l.Kind == TodoistKinds.Item && l.TodoistId == "1004");
            var seeds = Item(edit, "Seed list");
            var notes = seeds.Notes.Replace(
                "Subtask of: Water plants\n\n",
                "Subtask of: Water plants\n\n" + line + "\n\n",
                StringComparison.Ordinal);
            var old = System.Text.Json.Nodes.JsonNode.Parse(link.Imported)!
                .AsObject();
            old.Remove("duration");
            old.Remove("deadline");
            old["notes"] = notes;
            link.Imported = old.ToJsonString();
            seeds.Notes = notes;
            seeds.Duration = null;
            seeds.Deadline = null;
            await edit.SaveChangesAsync();
        }

        await ImportAsync();

        await using var db = _database.NewContext();
        var item = Item(db, "Seed list");
        Assert.DoesNotContain(line, item.Notes, StringComparison.Ordinal);
        Assert.Equal(new DateOnly(2031, 4, 1), item.Deadline);
        var (again, _) = await ImportAsync();
        Assert.Null(again);
    }
}
