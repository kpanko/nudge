namespace Nudge.Core.Tests;

public class ItemTests
{
    private static readonly TimeZoneInfo NewYork =
        TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    private static DateOnly Day(
        int year,
        int month,
        int day)
    {
        return new DateOnly(year, month, day);
    }

    /// <summary>An instant in November 2026, New York time.</summary>
    private static DateTimeOffset November(
        int day,
        int hour)
    {
        return new DateTimeOffset(
            2026,
            11,
            day,
            hour,
            0,
            0,
            TimeSpan.FromHours(-5));
    }

    private static Item Repeating(
        string rule,
        RecurrenceMode mode,
        DateOnly start)
    {
        var item = new Item("Water the plants");
        item.Repeat(RecurrenceRule.Parse(rule), mode, start);
        return item;
    }

    // Named regression test (MILESTONES.md M1). Do not weaken.
    [Fact]
    public void CompleteOnce_AdvancesOnce()
    {
        var daily = Repeating(
            "FREQ=DAILY",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 12));
        var weekly = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 13));
        var sixMonthly = Repeating(
            "FREQ=MONTHLY;INTERVAL=6",
            RecurrenceMode.AfterCompletion,
            Day(2026, 11, 1));

        daily.Complete(November(12, 8), NewYork);
        weekly.Complete(November(13, 8), NewYork);
        sixMonthly.Complete(November(12, 8), NewYork);

        Assert.Equal(Day(2026, 11, 13), daily.DueDate);
        Assert.Equal(Day(2026, 11, 20), weekly.DueDate);
        Assert.Equal(Day(2027, 5, 12), sixMonthly.DueDate);
        foreach (var item in new[] { daily, weekly, sixMonthly })
        {
            Assert.False(item.IsCompleted);
            Assert.Equal(item.DueDate, item.OccurrenceDate);
            Assert.NotNull(item.Recurrence);
        }
    }

    [Fact]
    public void CompleteTwice_AdvancesTwice()
    {
        var weekly = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 13));

        weekly.Complete(November(13, 8), NewYork);
        weekly.Complete(November(13, 9), NewYork);

        Assert.Equal(Day(2026, 11, 27), weekly.DueDate);
    }

    // The record keeps the occurrence the rule placed and the day it
    // was actually due, which differ once it has been rescheduled.
    [Fact]
    public void Complete_RepeatingItem_RecordsTheOccurrenceAndItsDueDate()
    {
        var weekly = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 13));
        weekly.SetDue(Day(2026, 11, 16), new TimeOnly(9, 0));

        var completion = weekly.Complete(November(16, 8), NewYork);

        Assert.Equal(weekly.Id, completion.ItemId);
        Assert.Equal(Day(2026, 11, 13), completion.OccurrenceDate);
        Assert.Equal(Day(2026, 11, 16), completion.DueDate);
        Assert.Equal(November(16, 8), completion.CompletedAt);
        Assert.Equal(Day(2026, 11, 20), weekly.OccurrenceDate);
    }

    [Fact]
    public void CompleteTwice_RecordsEachOccurrence()
    {
        var weekly = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 13));

        var first = weekly.Complete(November(13, 8), NewYork);
        var second = weekly.Complete(November(13, 9), NewYork);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(Day(2026, 11, 13), first.OccurrenceDate);
        Assert.Equal(Day(2026, 11, 20), second.OccurrenceDate);
        Assert.Equal(Day(2026, 11, 20), second.DueDate);
    }

    [Fact]
    public void Complete_OneOffItem_RecordsTheDueDateButNoOccurrence()
    {
        var item = new Item("Return the library books");
        item.SetDue(Day(2026, 11, 14), new TimeOnly(17, 0));

        var completion = item.Complete(November(13, 8), NewYork);

        Assert.Null(completion.OccurrenceDate);
        Assert.Equal(Day(2026, 11, 14), completion.DueDate);
        Assert.Equal(November(13, 8), item.CompletedAt);
    }

    [Fact]
    public void CompletingWouldChangeNothing_OnlyWhenNothingWouldMove()
    {
        Item Filter()
        {
            return Repeating(
                "FREQ=WEEKLY;INTERVAL=2",
                RecurrenceMode.AfterCompletion,
                Day(2026, 11, 27));
        }

        // Two weeks from the 13th is the 27th, the current one.
        var early = Filter();
        Assert.True(early.CompletingWouldChangeNothing(
            November(13, 8),
            NewYork));
        early.DeferUntil = Day(2026, 11, 20);
        Assert.True(early.CompletingWouldChangeNothing(
            November(13, 8),
            NewYork));
        Assert.False(early.CompletingWouldChangeNothing(
            November(14, 8),
            NewYork));

        var rescheduled = Filter();
        rescheduled.SetDue(Day(2026, 11, 14));
        Assert.False(rescheduled.CompletingWouldChangeNothing(
            November(13, 8),
            NewYork));

        var deferredPast = Filter();
        deferredPast.DeferUntil = Day(2026, 11, 30);
        Assert.False(deferredPast.CompletingWouldChangeNothing(
            November(13, 8),
            NewYork));

        var fixedSchedule = Repeating(
            "FREQ=WEEKLY;INTERVAL=2",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 27));
        Assert.False(fixedSchedule.CompletingWouldChangeNothing(
            November(13, 8),
            NewYork));

        var oneOff = new Item("Return the library books");
        Assert.False(oneOff.CompletingWouldChangeNothing(
            November(13, 8),
            NewYork));
    }

    [Fact]
    public void Complete_ItemWithNoDueDate_RecordsNeitherDate()
    {
        var item = new Item("Return the library books");

        var completion = item.Complete(November(13, 8), NewYork);

        Assert.Equal(item.Id, completion.ItemId);
        Assert.Null(completion.OccurrenceDate);
        Assert.Null(completion.DueDate);
        Assert.Equal(November(13, 8), completion.CompletedAt);
    }

    // Named regression test (MILESTONES.md M1). Do not weaken.
    [Fact]
    public void SettingDueDate_KeepsRepeatRule()
    {
        foreach (var mode in Enum.GetValues<RecurrenceMode>())
        {
            var item = Repeating(
                "FREQ=WEEKLY;BYDAY=FR",
                mode,
                Day(2026, 11, 13));
            var reminder = Reminder.FromDue(TimeSpan.FromMinutes(-30));
            item.AddReminder(reminder);
            var recurrence = item.Recurrence;

            item.SetDue(Day(2026, 11, 11), new TimeOnly(9, 0));
            item.SetDue(Day(2026, 11, 16));

            Assert.Equal(Day(2026, 11, 16), item.DueDate);
            Assert.NotNull(item.Recurrence);
            Assert.Same(recurrence, item.Recurrence);
            Assert.Equal(
                "FREQ=WEEKLY;BYDAY=FR",
                item.Recurrence.Rule.ToString());
            Assert.Equal(mode, item.Recurrence.Mode);
            Assert.Equal(Day(2026, 11, 13), item.OccurrenceDate);
            Assert.Same(reminder, Assert.Single(item.Reminders));
        }
    }

    [Fact]
    public void ClearDue_OnRepeatingItem_IsRefused()
    {
        var item = Repeating(
            "FREQ=DAILY",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 12));

        Assert.Throws<InvalidOperationException>(item.ClearDue);

        Assert.NotNull(item.Recurrence);
        Assert.Equal(Day(2026, 11, 12), item.DueDate);
    }

    [Fact]
    public void MovedEarlierAndCompleted_DoesNotComeRoundAgain()
    {
        var item = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 13));

        // Friday's occurrence is moved to Wednesday and done then.
        item.SetDue(Day(2026, 11, 11), new TimeOnly(9, 0));
        item.Complete(November(11, 10), NewYork);

        Assert.Equal(Day(2026, 11, 20), item.DueDate);
        Assert.Equal(Day(2026, 11, 20), item.OccurrenceDate);
        Assert.Equal(new TimeOnly(9, 0), item.DueTime);
    }

    [Fact]
    public void Complete_UsesTheOwnersLocalDay()
    {
        var item = Repeating(
            "FREQ=DAILY",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 12));

        // 03:00 UTC on the 13th is still the evening of the 12th.
        item.Complete(
            new DateTimeOffset(2026, 11, 13, 3, 0, 0, TimeSpan.Zero),
            NewYork);

        Assert.Equal(Day(2026, 11, 13), item.DueDate);
    }

    [Fact]
    public void Repeat_FixedSchedule_StartsOnFirstDayTheRuleAllows()
    {
        // The 11th is a Wednesday.
        var item = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 11));

        Assert.Equal(Day(2026, 11, 13), item.DueDate);
        Assert.Equal(Day(2026, 11, 13), item.OccurrenceDate);
    }

    [Fact]
    public void Repeat_RuleAlreadyEnded_IsRefused()
    {
        var item = new Item("Renew the passport");

        Assert.Throws<ArgumentException>(
            () => item.Repeat(
                RecurrenceRule.Parse("FREQ=DAILY;UNTIL=20261101"),
                RecurrenceMode.FixedSchedule,
                Day(2026, 11, 12)));

        Assert.Null(item.Recurrence);
        Assert.Null(item.DueDate);
    }

    [Fact]
    public void Repeat_ModeThatDoesNotExist_IsRefused()
    {
        var item = new Item("Water the plants");

        Assert.Throws<ArgumentOutOfRangeException>(
            () => item.Repeat(
                RecurrenceRule.Parse("FREQ=DAILY"),
                (RecurrenceMode)2,
                Day(2026, 11, 12)));

        Assert.Null(item.Recurrence);
        Assert.Null(item.DueDate);
    }

    [Fact]
    public void Repeat_OnAFinishedOneOffItem_IsRefused()
    {
        var item = new Item("Buy a ladder");
        item.SetDue(Day(2026, 11, 12), new TimeOnly(9, 0));
        item.Complete(November(12, 8), NewYork);

        Assert.Throws<InvalidOperationException>(
            () => item.Repeat(
                RecurrenceRule.Parse("FREQ=WEEKLY;BYDAY=FR"),
                RecurrenceMode.FixedSchedule,
                Day(2026, 11, 13)));

        Assert.Null(item.Recurrence);
        Assert.Null(item.OccurrenceDate);
        Assert.Equal(Day(2026, 11, 12), item.DueDate);
        Assert.Equal(new TimeOnly(9, 0), item.DueTime);
        Assert.Equal(November(12, 8), item.CompletedAt);
    }

    [Fact]
    public void Repeat_OnASeriesThatHasEnded_IsRefused()
    {
        var item = Repeating(
            "FREQ=DAILY;UNTIL=20261112",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 12));
        item.Complete(November(12, 8), NewYork);
        var recurrence = item.Recurrence;

        Assert.Throws<InvalidOperationException>(
            () => item.Repeat(
                RecurrenceRule.Parse("FREQ=DAILY"),
                RecurrenceMode.AfterCompletion,
                Day(2026, 11, 20)));

        Assert.Same(recurrence, item.Recurrence);
        Assert.Equal(Day(2026, 11, 12), item.OccurrenceDate);
        Assert.Equal(Day(2026, 11, 12), item.DueDate);
        Assert.Equal(November(12, 8), item.CompletedAt);
    }

    [Fact]
    public void Complete_LastOccurrence_FinishesTheItem()
    {
        var item = Repeating(
            "FREQ=DAILY;UNTIL=20261113",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 12));

        item.Complete(November(12, 8), NewYork);
        Assert.False(item.IsCompleted);

        item.Complete(November(13, 8), NewYork);
        Assert.Equal(November(13, 8), item.CompletedAt);
        Assert.Equal(Day(2026, 11, 13), item.DueDate);
    }

    [Fact]
    public void Complete_OneOffItem_FinishesIt()
    {
        var item = new Item("Buy a ladder");

        item.Complete(November(12, 8), NewYork);

        Assert.True(item.IsCompleted);
        Assert.Throws<InvalidOperationException>(
            () => item.Complete(November(12, 9), NewYork));
        Assert.Equal(November(12, 8), item.CompletedAt);
    }

    [Fact]
    public void Skip_MovesOnOneOccurrence_WithoutRecordingACompletion()
    {
        var item = Repeating(
            "FREQ=WEEKLY;BYDAY=TU",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 10));
        var recurrence = item.Recurrence;

        item.Skip(November(10, 7), NewYork);

        Assert.Equal(Day(2026, 11, 17), item.DueDate);
        Assert.Equal(Day(2026, 11, 17), item.OccurrenceDate);
        Assert.Same(recurrence, item.Recurrence);
        Assert.False(item.IsCompleted);
    }

    [Fact]
    public void Skip_WhenLate_GoesToTheNextOccurrenceAfterToday()
    {
        var item = Repeating(
            "FREQ=WEEKLY;BYDAY=TU",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 3));

        item.Skip(November(12, 7), NewYork);

        Assert.Equal(Day(2026, 11, 17), item.DueDate);
    }

    [Fact]
    public void Skip_KeepsTheTimeAndMovesTheDeferDate()
    {
        var item = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 13));
        item.SetDue(Day(2026, 11, 13), new TimeOnly(7, 0));
        item.DeferUntil = Day(2026, 11, 11);

        item.Skip(November(13, 8), NewYork);

        Assert.Equal(Day(2026, 11, 20), item.DueDate);
        Assert.Equal(new TimeOnly(7, 0), item.DueTime);
        Assert.Equal(Day(2026, 11, 18), item.DeferUntil);
    }

    [Fact]
    public void Skip_IsRefused_ForAnItemThatDoesNotRepeat_OrHasNoMore()
    {
        var oneOff = new Item("Buy a ladder");
        var last = Repeating(
            "FREQ=DAILY;UNTIL=20261112",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 12));

        Assert.Throws<InvalidOperationException>(
            () => oneOff.Skip(November(12, 8), NewYork));
        Assert.Throws<InvalidOperationException>(
            () => last.Skip(November(12, 8), NewYork));
        Assert.Equal(Day(2026, 11, 12), last.DueDate);
        Assert.False(last.IsCompleted);
    }

    [Fact]
    public void Next_SaysWhereSkippingWouldGo_WithoutMovingTheItem()
    {
        var item = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 13));
        item.SetDue(Day(2026, 11, 13), new TimeOnly(7, 0));
        item.DeferUntil = Day(2026, 11, 11);

        var next = item.Next(November(13, 8), NewYork);
        item.Skip(November(13, 8), NewYork);

        Assert.Equal(
            new NextOccurrence(item.DueDate!.Value, item.DeferUntil),
            next);
        Assert.Equal(Day(2026, 11, 20), next!.Date);
    }

    [Fact]
    public void Next_IsNull_ForAnItemThatDoesNotRepeat_OrHasNoMore()
    {
        var oneOff = new Item("Buy a ladder");
        var last = Repeating(
            "FREQ=DAILY;UNTIL=20261112",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 12));

        Assert.Null(oneOff.Next(November(12, 8), NewYork));
        Assert.Null(last.Next(November(12, 8), NewYork));
    }

    [Fact]
    public void Next_DropsADeferDate_ThatWouldFallBeforeTheCalendar()
    {
        // Done early, so the next date comes before the one done.
        var item = Repeating(
            "FREQ=DAILY",
            RecurrenceMode.AfterCompletion,
            Day(2026, 11, 20));
        item.DeferUntil = DateOnly.MinValue;

        var next = item.Next(November(12, 8), NewYork);

        Assert.Equal(new NextOccurrence(Day(2026, 11, 13), null), next);
    }

    [Fact]
    public void StopRepeating_KeepsTheDueDate()
    {
        var item = Repeating(
            "FREQ=DAILY",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 12));

        item.StopRepeating();
        item.Complete(November(12, 8), NewYork);

        Assert.Null(item.Recurrence);
        Assert.Null(item.OccurrenceDate);
        Assert.Equal(Day(2026, 11, 12), item.DueDate);
        Assert.True(item.IsCompleted);
    }

    [Fact]
    public void Complete_MovesDeferDateWithTheOccurrence()
    {
        var item = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 13));
        item.DeferUntil = Day(2026, 11, 11);

        item.Complete(November(13, 8), NewYork);

        Assert.Equal(Day(2026, 11, 18), item.DeferUntil);
    }

    [Fact]
    public void Complete_DropsDeferDateLaterThanTheOccurrence()
    {
        var item = Repeating(
            "FREQ=DAILY",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 12));
        item.DeferUntil = Day(2026, 11, 14);

        item.Complete(November(12, 8), NewYork);

        Assert.Null(item.DeferUntil);
    }

    [Fact]
    public void Delete_MarksTheItem_AndChangesNothingElse()
    {
        var item = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 13));
        var reminder = Reminder.FromDue(TimeSpan.FromMinutes(-30));
        item.AddReminder(reminder);
        Assert.False(item.IsDeleted);
        Assert.Null(item.DeletedAt);

        item.Delete(November(13, 8));

        Assert.True(item.IsDeleted);
        Assert.Equal(November(13, 8), item.DeletedAt);
        Assert.False(item.IsCompleted);
        Assert.Equal(Day(2026, 11, 13), item.DueDate);
        Assert.NotNull(item.Recurrence);
        Assert.Same(reminder, Assert.Single(item.Reminders));
    }

    [Fact]
    public void Delete_Twice_IsRefused()
    {
        var item = new Item("Buy a ladder");
        item.Delete(November(12, 8));

        Assert.Throws<InvalidOperationException>(
            () => item.Delete(November(12, 9)));

        Assert.Equal(November(12, 8), item.DeletedAt);
    }

    [Fact]
    public void NewItem_StartsInTheInbox()
    {
        var item = new Item("  Call the plumber ");

        Assert.Equal("Call the plumber", item.Title);
        Assert.Equal(ItemState.Inbox, item.State);
        Assert.Equal(Priority.None, item.Priority);
        Assert.Null(item.Project);
        Assert.Null(item.DueDate);
        Assert.NotEqual(Guid.Empty, item.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankTitle_IsRefused(string title)
    {
        Assert.Throws<ArgumentException>(() => new Item(title));

        var item = new Item("Call the plumber");
        Assert.Throws<ArgumentException>(() => item.Title = title);
    }

    // Any number can be cast to an enum. An item whose state is
    // not one of the lists would not be shown anywhere.
    [Fact]
    public void StateOrPriorityThatDoesNotExist_IsRefused()
    {
        var item = new Item("Call the plumber")
        {
            State = ItemState.Someday,
            Priority = Priority.High,
        };

        Assert.Throws<ArgumentOutOfRangeException>(
            () => item.State = (ItemState)4);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => item.Priority = (Priority)(-1));

        Assert.Equal(ItemState.Someday, item.State);
        Assert.Equal(Priority.High, item.Priority);
    }

    [Fact]
    public void Contexts_AreASet()
    {
        var item = new Item("Call the plumber");
        var phone = new Context("phone");

        item.AddContext(phone);
        item.AddContext(phone);
        Assert.Same(phone, Assert.Single(item.Contexts));

        item.RemoveContext(phone);
        Assert.Empty(item.Contexts);
    }

    [Fact]
    public void RecordPastCompletion_LeavesTheItemAsItIs()
    {
        var item = Repeating(
            "FREQ=WEEKLY;BYDAY=FR",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 13));

        var completion = item.RecordPastCompletion(
            November(6, 9),
            Day(2026, 11, 6),
            Day(2026, 11, 7));

        Assert.Equal(item.Id, completion.ItemId);
        Assert.Equal(November(6, 9), completion.CompletedAt);
        Assert.Equal(Day(2026, 11, 6), completion.OccurrenceDate);
        Assert.Equal(Day(2026, 11, 7), completion.DueDate);
        Assert.False(item.IsCompleted);
        Assert.Equal(Day(2026, 11, 13), item.DueDate);
        Assert.Equal(Day(2026, 11, 13), item.OccurrenceDate);
    }

    [Fact]
    public void RecordPastCompletion_OnAFinishedItem_IsAllowed()
    {
        var item = new Item("File taxes");
        item.Complete(November(12, 8), NewYork);

        var completion = item.RecordPastCompletion(
            November(2, 8),
            null,
            null);

        Assert.Equal(November(2, 8), completion.CompletedAt);
        Assert.Equal(November(12, 8), item.CompletedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(Item.MaxDurationMinutes + 1)]
    public void Duration_OutsideOneMinuteToAWeek_IsRefused(int minutes)
    {
        var item = new Item("Paint the fence") { Duration = 30 };

        Assert.Throws<ArgumentOutOfRangeException>(
            () => item.Duration = minutes);
        Assert.Equal(30, item.Duration);
    }

    [Fact]
    public void DurationAndDeadline_SurviveRescheduleAndEachOccurrence()
    {
        var item = Repeating(
            "FREQ=WEEKLY",
            RecurrenceMode.FixedSchedule,
            Day(2026, 11, 2));
        item.Duration = Item.MaxDurationMinutes;
        item.Deadline = Day(2026, 12, 24);

        item.SetDue(Day(2026, 11, 4));
        item.Complete(November(4, 9), NewYork);
        item.Complete(November(11, 9), NewYork);

        Assert.Equal(Day(2026, 11, 16), item.DueDate);
        Assert.Equal(Item.MaxDurationMinutes, item.Duration);
        Assert.Equal(Day(2026, 12, 24), item.Deadline);

        item.StopRepeating();
        item.Complete(November(12, 9), NewYork);
        Assert.True(item.IsCompleted);
        Assert.Equal(Day(2026, 12, 24), item.Deadline);
        Assert.Equal(Item.MaxDurationMinutes, item.Duration);

        item.Duration = null;
        Assert.Null(item.Duration);
    }
}
