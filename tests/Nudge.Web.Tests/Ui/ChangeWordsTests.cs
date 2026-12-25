using Nudge.Core;
using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>What a write from the web UI did, in the words the
/// Undo bar and the Changes page show.</summary>
public sealed class ChangeWordsTests
{
    private static readonly DateOnly Today = new(2026, 12, 5);

    private static readonly TimeZoneInfo NewYork =
        TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    /// <summary>Midday in New York on Saturday 5 December 2026.
    /// </summary>
    private static readonly DateTimeOffset Now =
        new(2026, 12, 5, 17, 0, 0, TimeSpan.Zero);

    private static readonly HashSet<string> Processing =
        ["list", "projectId", "deferUntil"];

    private static Item Weekly(string title)
    {
        var item = new Item(title);
        item.Repeat(
            RecurrenceRule.Parse("FREQ=WEEKLY;BYDAY=TU"),
            RecurrenceMode.FixedSchedule,
            new DateOnly(2026, 12, 1));
        return item;
    }

    [Fact]
    public void Completed_AnItemThatDoesNotRepeat_NamesIt()
    {
        var item = new Item("Post the parcel");
        item.Complete(Now, NewYork);

        Assert.Equal(
            "Completed 'Post the parcel'",
            ChangeWords.Completed(item, Today));
    }

    [Fact]
    public void Completed_ARepeatingItem_SaysWhenItIsNext()
    {
        var item = Weekly("Water the plants");
        item.Complete(Now, NewYork);

        Assert.Equal(
            "Completed 'Water the plants'; next on Tue 8 Dec",
            ChangeWords.Completed(item, Today));
    }

    [Fact]
    public void Completed_TheLastOfASeries_SaysNoNextOne()
    {
        var item = new Item("Take the pills");
        item.Repeat(
            RecurrenceRule.Parse("FREQ=DAILY;UNTIL=20261205"),
            RecurrenceMode.FixedSchedule,
            new DateOnly(2026, 12, 5));
        item.Complete(Now, NewYork);

        Assert.True(item.IsCompleted);
        Assert.Equal(
            "Completed 'Take the pills'",
            ChangeWords.Completed(item, Today));
    }

    [Fact]
    public void Edited_ProcessingFromTheInbox_SaysWhereItWent()
    {
        var item = new Item("Book recommendation from Sam")
        {
            State = ItemState.NextAction,
            Project = new Project("Work"),
        };

        Assert.Equal(
            "Moved 'Book recommendation from Sam' to Next actions · Work",
            ChangeWords.Edited(item, item.Title, Processing, Today));

        item.Project = null;
        item.DeferUntil = new DateOnly(2027, 1, 4);
        Assert.Equal(
            "Moved 'Book recommendation from Sam' to Next actions,"
            + " deferred until Mon 4 Jan 2027",
            ChangeWords.Edited(item, item.Title, Processing, Today));

        item.State = ItemState.Inbox;
        item.DeferUntil = null;
        Assert.Equal(
            "Moved 'Book recommendation from Sam' to the inbox",
            ChangeWords.Edited(item, item.Title, Processing, Today));
    }

    [Theory]
    [InlineData("notes", "Changed the notes of 'Fix the gate'")]
    [InlineData("list", "Moved 'Fix the gate' to Someday/maybe")]
    [InlineData("priority", "Set 'Fix the gate' to low priority")]
    [InlineData("projectId", "Moved 'Fix the gate' to the project House")]
    [InlineData("deferUntil", "Deferred 'Fix the gate' until Mon 7 Dec")]
    [InlineData(
        "doNotAutoReschedule",
        "Set 'Fix the gate' not to reschedule on its own")]
    [InlineData("duration", "Set the duration of 'Fix the gate' to 1h 30m")]
    [InlineData("deadline", "Set the deadline of 'Fix the gate' to Mon 7 Dec")]
    public void Edited_OneField_SaysWhatItBecame(
        string field,
        string expected)
    {
        var item = new Item("Fix the gate")
        {
            State = ItemState.Someday,
            Priority = Priority.Low,
            Project = new Project("House"),
            DeferUntil = new DateOnly(2026, 12, 7),
            DoNotAutoReschedule = true,
            Duration = 90,
            Deadline = new DateOnly(2026, 12, 7),
        };

        Assert.Equal(
            expected,
            ChangeWords.Edited(item, item.Title, Fields(field), Today));
    }

    [Theory]
    [InlineData("duration", "Cleared the duration of 'Fix the gate'")]
    [InlineData("deadline", "Cleared the deadline of 'Fix the gate'")]
    [InlineData("priority", "Set 'Fix the gate' to no priority")]
    [InlineData("projectId", "Took 'Fix the gate' out of its project")]
    [InlineData("deferUntil", "Stopped deferring 'Fix the gate'")]
    [InlineData(
        "doNotAutoReschedule",
        "Set 'Fix the gate' to reschedule on its own")]
    [InlineData("list", "Moved 'Fix the gate' to the inbox")]
    public void Edited_OneFieldCleared_SaysSo(
        string field,
        string expected)
    {
        var item = new Item("Fix the gate");

        Assert.Equal(
            expected,
            ChangeWords.Edited(item, item.Title, Fields(field), Today));
    }

    [Fact]
    public void Edited_TheTitle_NamesTheOldAndTheNew()
    {
        var item = new Item("Fix the gate before winter");

        Assert.Equal(
            "Renamed 'Fix the gate' to 'Fix the gate before winter'",
            ChangeWords.Edited(item, "Fix the gate", Fields("title"), Today));
    }

    [Fact]
    public void Edited_OtherFieldsTogether_StillNamesTheItem()
    {
        var item = new Item("Fix the gate");

        Assert.Equal(
            "Edited 'Fix the gate'",
            ChangeWords.Edited(
                item,
                item.Title,
                Fields("title", "notes"),
                Today));
    }

    [Fact]
    public void Rescheduled_SaysTheNewDueDate_AndTimeIfAny()
    {
        var item = new Item("Call the bank");
        item.SetDue(new DateOnly(2026, 12, 7));

        Assert.Equal(
            "Changed the due date of 'Call the bank' to Mon 7 Dec",
            ChangeWords.Rescheduled(item, timeOnly: false, Today));

        item.SetDue(new DateOnly(2026, 12, 7), new TimeOnly(9, 30));
        Assert.Equal(
            "Changed the due date of 'Call the bank' to Mon 7 Dec 09:30",
            ChangeWords.Rescheduled(item, timeOnly: false, Today));
        Assert.Equal(
            "Changed the due time of 'Call the bank' to 09:30",
            ChangeWords.Rescheduled(item, timeOnly: true, Today));

        item.SetDue(new DateOnly(2026, 12, 7));
        Assert.Equal(
            "Cleared the due time of 'Call the bank'",
            ChangeWords.Rescheduled(item, timeOnly: true, Today));
    }

    [Fact]
    public void Repeating_SaysTheRuleAndTheNextDate()
    {
        var item = Weekly("Water the plants");

        Assert.Equal(
            "Set 'Water the plants' to repeat every week on Tuesday,"
            + " on a fixed schedule; next on Tue 1 Dec",
            ChangeWords.Repeating(item, Today));
    }

    // Rules the words cannot say (from PlainWordsTests) are given as
    // written, not lowercased into "fREQ=...".
    [Theory]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=1,15")]
    [InlineData("FREQ=WEEKLY;BYDAY=FR;WKST=SU")]
    [InlineData("FREQ=WEEKLY;INTERVAL=2;BYDAY=SU;WKST=SU")]
    [InlineData("FREQ=MONTHLY;BYDAY=1MO,3MO")]
    public void Repeating_ARuleTheWordsCannotSay_GivesItAsWritten(
        string text)
    {
        var rule = RecurrenceRule.Parse(text);
        var item = new Item("Water the plants");
        item.Repeat(
            rule,
            RecurrenceMode.FixedSchedule,
            new DateOnly(2026, 12, 1));

        var words = ChangeWords.Repeating(item, Today);

        Assert.Equal(
            $"Set 'Water the plants' to repeat by the rule {rule}"
            + " (on a fixed schedule); next on "
            + Plain.Absolute(item.DueDate!.Value, Today),
            words);
        Assert.DoesNotContain("fREQ", words, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOtherItemWrites_NameTheItem()
    {
        var item = new Item("Call the bank");
        item.SetDue(new DateOnly(2026, 12, 7), new TimeOnly(9, 0));

        Assert.Equal(
            "Cleared the due date of 'Call the bank'",
            ChangeWords.DueCleared(item));
        Assert.Equal(
            "Stopped repeating 'Call the bank'",
            ChangeWords.StoppedRepeating(item));
        Assert.Equal("Deleted 'Call the bank'", ChangeWords.Deleted(item));
        Assert.Equal(
            "Added the context phone to 'Call the bank'",
            ChangeWords.ContextAdded(item, "phone"));
        Assert.Equal(
            "Removed the context phone from 'Call the bank'",
            ChangeWords.ContextRemoved(item, "phone"));
        Assert.Equal(
            "Added a reminder to 'Call the bank', 15 minutes before the"
            + " due time",
            ChangeWords.ReminderAdded(item, -15));
        Assert.Equal(
            "Removed a reminder from 'Call the bank'",
            ChangeWords.ReminderRemoved(item));
        Assert.Equal(
            "Created the project 'House'",
            ChangeWords.ProjectCreated("House"));
        Assert.Equal(
            "Created the context 'phone'",
            ChangeWords.ContextCreated("phone"));
    }

    [Fact]
    public void ProjectEdits_SayWhatChanged()
    {
        Assert.Equal(
            "Renamed the project 'Shed' to 'Fix the shed'",
            ChangeWords.ProjectEdited(
                "Shed",
                "Fix the shed",
                renamed: true,
                moved: false,
                "Home"));
        Assert.Equal(
            "Moved the project 'Shed' into 'Home'",
            ChangeWords.ProjectEdited(
                "Shed",
                "Shed",
                renamed: false,
                moved: true,
                "Home"));
        Assert.Equal(
            "Moved the project 'Shed' to the top level",
            ChangeWords.ProjectEdited(
                "Shed",
                "Shed",
                renamed: false,
                moved: true,
                null));
        Assert.Equal(
            "Renamed the project 'Shed' to 'Fix the shed' and moved it"
            + " into 'Home'",
            ChangeWords.ProjectEdited(
                "Shed",
                "Fix the shed",
                renamed: true,
                moved: true,
                "Home"));
        Assert.Equal(
            "Made the project 'Groceries' a checklist",
            ChangeWords.ProjectEdited(
                "Groceries",
                "Groceries",
                renamed: false,
                moved: false,
                null,
                checklist: true));
        Assert.Equal(
            "Renamed the project 'Food' to 'Groceries' and made it an"
            + " ordinary project",
            ChangeWords.ProjectEdited(
                "Food",
                "Groceries",
                renamed: true,
                moved: false,
                null,
                checklist: false));
        Assert.Equal(
            "Deleted the project 'Shed'",
            ChangeWords.ProjectDeleted("Shed"));
    }

    [Fact]
    public void Undid_NamesWhatWasTakenBack_WithoutPilingUp()
    {
        const string Done = "Completed 'Water the plants'; next on Tue 8 Dec";

        var undo = ChangeWords.Undid(Done);
        var redo = ChangeWords.Undid(undo);

        Assert.Equal("Undid: " + Done, undo);
        Assert.Equal("Redid: " + Done, redo);
        Assert.Equal(undo, ChangeWords.Undid(redo));
        Assert.Equal("Undid: Edit item", ChangeWords.Undid("Edit item"));
    }

    [Theory]
    [InlineData("Completed 'Water the plants'", "Completed 'Water the plants'.")]
    [InlineData("Edit item", "Edit item.")]
    [InlineData("Undid: Renamed 'Why' to 'Why?'", "Undid: Renamed 'Why' to 'Why?'.")]
    [InlineData("Done already.", "Done already.")]
    [InlineData("", "Done.")]
    public void Sentence_EndsTheWords_WithoutTheChangeNumber(
        string description,
        string expected)
    {
        Assert.Equal(expected, ChangeWords.Sentence(description));
    }

    private static HashSet<string> Fields(params string[] names)
    {
        return [.. names];
    }
}
