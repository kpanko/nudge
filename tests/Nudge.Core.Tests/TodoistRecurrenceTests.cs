using Nudge.Core.Import;

namespace Nudge.Core.Tests;

public class TodoistRecurrenceTests
{
    private const string Fixed = "fixed";
    private const string After = "after";

    [Theory]
    [InlineData("every day", "FREQ=DAILY", Fixed)]
    [InlineData("Every Day", "FREQ=DAILY", Fixed)]
    [InlineData("daily", "FREQ=DAILY", Fixed)]
    [InlineData("weekly", "FREQ=WEEKLY", Fixed)]
    [InlineData("monthly", "FREQ=MONTHLY", Fixed)]
    [InlineData("yearly", "FREQ=YEARLY", Fixed)]
    [InlineData("annually", "FREQ=YEARLY", Fixed)]
    [InlineData("every week", "FREQ=WEEKLY", Fixed)]
    [InlineData("every month", "FREQ=MONTHLY", Fixed)]
    [InlineData("every year", "FREQ=YEARLY", Fixed)]
    [InlineData("every 3 days", "FREQ=DAILY;INTERVAL=3", Fixed)]
    [InlineData("every 2 weeks", "FREQ=WEEKLY;INTERVAL=2", Fixed)]
    [InlineData("every 6 months", "FREQ=MONTHLY;INTERVAL=6", Fixed)]
    [InlineData("every 1 year", "FREQ=YEARLY", Fixed)]
    [InlineData("every other day", "FREQ=DAILY;INTERVAL=2", Fixed)]
    [InlineData("every other month", "FREQ=MONTHLY;INTERVAL=2", Fixed)]
    [InlineData("every! day", "FREQ=DAILY", After)]
    [InlineData("every! 4 days", "FREQ=DAILY;INTERVAL=4", After)]
    [InlineData("every! week", "FREQ=WEEKLY", After)]
    [InlineData("every! 5 weeks", "FREQ=WEEKLY;INTERVAL=5", After)]
    [InlineData("every! month", "FREQ=MONTHLY", After)]
    [InlineData("every! 4 months", "FREQ=MONTHLY;INTERVAL=4", After)]
    [InlineData("every! 2 years", "FREQ=YEARLY;INTERVAL=2", After)]
    [InlineData("after 10 days", "FREQ=DAILY;INTERVAL=10", After)]
    [InlineData("every weekday", "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", Fixed)]
    [InlineData("every workday", "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", Fixed)]
    [InlineData("every tuesday", "FREQ=WEEKLY;BYDAY=TU", Fixed)]
    [InlineData("every thu", "FREQ=WEEKLY;BYDAY=TH", Fixed)]
    [InlineData("every thurs", "FREQ=WEEKLY;BYDAY=TH", Fixed)]
    [InlineData("every mondays", "FREQ=WEEKLY;BYDAY=MO", Fixed)]
    [InlineData(
        "every mon, wed and fri",
        "FREQ=WEEKLY;BYDAY=MO,WE,FR",
        Fixed)]
    [InlineData("every tue thu", "FREQ=WEEKLY;BYDAY=TU,TH", Fixed)]
    [InlineData(
        "every other saturday",
        "FREQ=WEEKLY;INTERVAL=2;BYDAY=SA",
        Fixed)]
    [InlineData("every sat & sun", "FREQ=WEEKLY;BYDAY=SA,SU", Fixed)]
    [InlineData("every mons", "FREQ=WEEKLY;BYDAY=MO", Fixed)]
    [InlineData("everyday", "FREQ=DAILY", Fixed)]
    [InlineData("quarterly", "FREQ=MONTHLY;INTERVAL=3", Fixed)]
    [InlineData("every quarter", "FREQ=MONTHLY;INTERVAL=3", Fixed)]
    [InlineData("every! quarter", "FREQ=MONTHLY;INTERVAL=3", After)]
    [InlineData("every! other week", "FREQ=WEEKLY;INTERVAL=2", After)]
    [InlineData("every 2nd", "FREQ=MONTHLY;BYMONTHDAY=2", Fixed)]
    [InlineData(
        "every 2nd may",
        "FREQ=YEARLY;BYMONTH=5;BYMONTHDAY=2",
        Fixed)]
    [InlineData(
        "every mar 2",
        "FREQ=YEARLY;BYMONTH=3;BYMONTHDAY=2",
        Fixed)]
    [InlineData("every first monday", "FREQ=MONTHLY;BYDAY=1MO", Fixed)]
    [InlineData("every 3rd wed", "FREQ=MONTHLY;BYDAY=3WE", Fixed)]
    [InlineData("every last friday", "FREQ=MONTHLY;BYDAY=-1FR", Fixed)]
    [InlineData(
        "every second tuesday of the month",
        "FREQ=MONTHLY;BYDAY=2TU",
        Fixed)]
    [InlineData(
        "every 4th thursday in november",
        "FREQ=YEARLY;BYMONTH=11;BYDAY=4TH",
        Fixed)]
    [InlineData(
        "every last monday of may",
        "FREQ=YEARLY;BYMONTH=5;BYDAY=-1MO",
        Fixed)]
    [InlineData("every 15th", "FREQ=MONTHLY;BYMONTHDAY=15", Fixed)]
    [InlineData(
        "every 1st and 15th",
        "FREQ=MONTHLY;BYMONTHDAY=1,15",
        Fixed)]
    [InlineData("every last day", "FREQ=MONTHLY;BYMONTHDAY=-1", Fixed)]
    [InlineData(
        "every 10th and last day of the month",
        "FREQ=MONTHLY;BYMONTHDAY=-1,10",
        Fixed)]
    [InlineData(
        "every march 3",
        "FREQ=YEARLY;BYMONTH=3;BYMONTHDAY=3",
        Fixed)]
    [InlineData(
        "every sept 9th",
        "FREQ=YEARLY;BYMONTH=9;BYMONTHDAY=9",
        Fixed)]
    [InlineData(
        "every 2 february",
        "FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=2",
        Fixed)]
    [InlineData(
        "every 29 feb",
        "FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=29",
        Fixed)]
    public void Translate_KnownForms(
        string text,
        string rule,
        string mode)
    {
        var result = TodoistRecurrence.Translate(text);

        Assert.True(result.Succeeded, result.Refusal);
        Assert.Null(result.Refusal);
        var repeat = result.Repeat!;
        Assert.Equal(rule, repeat.Rule.ToString());
        Assert.Equal(
            mode == After
                ? RecurrenceMode.AfterCompletion
                : RecurrenceMode.FixedSchedule,
            repeat.Mode);
        Assert.Null(repeat.Start);
        Assert.Null(repeat.Time);
    }

    [Theory]
    [InlineData("every day at 07:15", 7, 15)]
    [InlineData("every day at 7:15", 7, 15)]
    [InlineData("every day at 6am", 6, 0)]
    [InlineData("every day at 6 am", 6, 0)]
    [InlineData("every day at 11:45pm", 23, 45)]
    [InlineData("every day at 12pm", 12, 0)]
    [InlineData("every day at 12am", 0, 0)]
    [InlineData("every day at noon", 12, 0)]
    [InlineData("every day at midnight", 0, 0)]
    [InlineData("every! 2 weeks at 13:00", 13, 0)]
    public void Translate_TakesTheTime(
        string text,
        int hour,
        int minute)
    {
        var repeat = TodoistRecurrence.Translate(text).Repeat;

        Assert.NotNull(repeat);
        Assert.Equal(new TimeOnly(hour, minute), repeat.Time);
    }

    [Fact]
    public void Translate_ReadsClausesInAnyOrder()
    {
        var a = TodoistRecurrence.Translate(
            "every 2 months at 9:30 starting on 2031-04-05"
            + " ending 2032-01-01").Repeat;
        var b = TodoistRecurrence.Translate(
            "every 2 months ending on 2032-01-01 from 2031-04-05"
            + " at 9:30").Repeat;

        foreach (var repeat in new[] { a, b })
        {
            Assert.NotNull(repeat);
            Assert.Equal(
                "FREQ=MONTHLY;INTERVAL=2;UNTIL=20320101",
                repeat.Rule.ToString());
            Assert.Equal(new DateOnly(2031, 4, 5), repeat.Start);
            Assert.Equal(new TimeOnly(9, 30), repeat.Time);
        }
    }

    [Theory]
    [InlineData("every day until 04/05/2031", true, 4, 5)]
    [InlineData("every day until 04/05/2031", false, 5, 4)]
    public void Translate_ReadsTheEndDateByTheAccountsFormat(
        string text,
        bool monthFirst,
        int month,
        int day)
    {
        var repeat = TodoistRecurrence.Translate(text, monthFirst).Repeat;

        Assert.NotNull(repeat);
        Assert.Equal(new DateOnly(2031, month, day), repeat.Rule.Until);
    }

    [Fact]
    public void Translate_UntilEndsTheRule()
    {
        var repeat = TodoistRecurrence.Translate(
            "every day until 2030-06-30").Repeat;

        Assert.NotNull(repeat);
        Assert.Equal(new DateOnly(2030, 6, 30), repeat.Rule.Until);
    }

    [Fact]
    public void Translate_AfterCompletionKeepsItsStartAndTime()
    {
        var repeat = TodoistRecurrence.Translate(
            "every! 3 months at 08:00 starting on 2031-02-10").Repeat;

        Assert.NotNull(repeat);
        Assert.Equal(RecurrenceMode.AfterCompletion, repeat.Mode);
        Assert.Equal("FREQ=MONTHLY;INTERVAL=3", repeat.Rule.ToString());
        Assert.Equal(new DateOnly(2031, 2, 10), repeat.Start);
        Assert.Equal(new TimeOnly(8, 0), repeat.Time);
    }

    [Fact]
    public void Translate_UntilWorksAfterCompletionToo()
    {
        var repeat = TodoistRecurrence.Translate(
            "every! 2 weeks until 2031-09-01").Repeat;

        Assert.NotNull(repeat);
        Assert.Equal(RecurrenceMode.AfterCompletion, repeat.Mode);
        Assert.Equal(new DateOnly(2031, 9, 1), repeat.Rule.Until);
    }

    [Theory]
    [InlineData("every sun starting on 03/04/2031", true, 3, 4)]
    [InlineData("every sun starting on 03/04/2031", false, 4, 3)]
    [InlineData("every sun starting 12/25/2031", true, 12, 25)]
    [InlineData("every sun from 25/12/2031", false, 12, 25)]
    public void Translate_ReadsNumericDatesByTheAccountsFormat(
        string text,
        bool monthFirst,
        int month,
        int day)
    {
        var repeat = TodoistRecurrence.Translate(text, monthFirst).Repeat;

        Assert.NotNull(repeat);
        Assert.Equal(new DateOnly(2031, month, day), repeat.Start);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tomorrow")]
    [InlineData("every")]
    [InlineData("every hour")]
    [InlineData("every 2 hours")]
    [InlineData("every 3rd workday")]
    [InlineData("every 0 days")]
    [InlineData("every 99999999999 days")]
    [InlineData("every 500 years")]
    [InlineData("every! monday")]
    [InlineData("every! weekday")]
    [InlineData("after friday")]
    [InlineData("every sixth monday")]
    [InlineData("every 32nd")]
    [InlineData("every 0th")]
    [InlineData("every february 30")]
    [InlineData("every april 31")]
    [InlineData("every day at 9")]
    [InlineData("every day at 25:00")]
    [InlineData("every day at 13pm")]
    [InlineData("every day at 9am at 10am")]
    [InlineData("every day starting on next week")]
    [InlineData("every day starting on 2031-02-30")]
    [InlineData("every day starting on 13/13/2031")]
    [InlineData("every day ending 2031-01-01 starting 2031-02-01")]
    [InlineData("every day from 2031-01-01 starting 2031-02-01")]
    [InlineData("every day for 3 weeks")]
    [InlineData("every jour")]
    [InlineData("every weekend")]
    [InlineData("every other mon and thu")]
    [InlineData("every day until 05.04.2031")]
    [InlineData("every day until 05-04-2031")]
    [InlineData("every day until 05/04/31")]
    [InlineData("every 5000 months")]
    [InlineData("every 2 15 27")]
    [InlineData("every 14 jan 14 apr")]
    [InlineData("every 1st wed jan")]
    [InlineData("every 14 days 7am")]
    [InlineData("ev monday")]
    public void Translate_RefusesWithAReason(string text)
    {
        var result = TodoistRecurrence.Translate(text);

        Assert.False(result.Succeeded);
        Assert.Null(result.Repeat);
        Assert.False(string.IsNullOrWhiteSpace(result.Refusal));
    }

    [Theory]
    [InlineData("every ١٥th")]
    [InlineData("every ٣ may")]
    [InlineData("every day at ٩:٠٠")]
    [InlineData("every day starting ٠١/٠٢/2031")]
    [InlineData("every １２ days")]
    [InlineData("every day")]
    [InlineData("every day at 9:99")]
    [InlineData("every 2nd 3rd sunday")]
    [InlineData("every 1st and 2nd and last day of every month")]
    public void Translate_NeverThrows(string text)
    {
        var result = TodoistRecurrence.Translate(text);

        Assert.True(result.Succeeded ^ (result.Refusal is not null));
    }
}
