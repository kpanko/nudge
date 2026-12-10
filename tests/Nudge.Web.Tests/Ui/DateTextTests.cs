using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>The words a picker's typed boxes read: dates as of a
/// Wednesday, 9 Dec 2026, and times.</summary>
public sealed class DateTextTests
{
    private static readonly DateOnly Today = new(2026, 12, 9);

    [Theory]
    [InlineData("today", "2026-12-09")]
    [InlineData("  TOD ", "2026-12-09")]
    [InlineData("tomorrow", "2026-12-10")]
    [InlineData("tom", "2026-12-10")]
    [InlineData("fri", "2026-12-11")]
    [InlineData("friday", "2026-12-11")]
    [InlineData("wed", "2026-12-09")]
    [InlineData("tue", "2026-12-15")]
    [InlineData("next friday", "2026-12-18")]
    [InlineData("next   wed", "2026-12-23")]
    [InlineData("next week", "2026-12-14")]
    [InlineData("this weekend", "2026-12-12")]
    [InlineData("next month", "2027-01-09")]
    [InlineData("in 3 days", "2026-12-12")]
    [InlineData("in 2 weeks", "2026-12-23")]
    [InlineData("+1 month", "2027-01-09")]
    [InlineData("12 jan", "2027-01-12")]
    [InlineData("jan 12", "2027-01-12")]
    [InlineData("January 12th", "2027-01-12")]
    [InlineData("sept 3", "2027-09-03")]
    [InlineData("dec 9", "2026-12-09")]
    [InlineData("8 dec", "2027-12-08")]
    [InlineData("Fri 11 Dec 2026", "2026-12-11")]
    [InlineData("Mon 7 Dec 2026", "2026-12-07")]
    [InlineData("11 Dec 2025", "2025-12-11")]
    [InlineData("dec 25, 2027", "2027-12-25")]
    [InlineData("2026-12-25", "2026-12-25")]
    [InlineData("27/1", "2027-01-27")]
    [InlineData("1/27", "2027-01-27")]
    [InlineData("27/1/2028", "2028-01-27")]
    [InlineData("4/4", "2027-04-04")]
    [InlineData("29 feb", "2028-02-29")]
    public void ReadsADate(
        string text,
        string expected)
    {
        Assert.True(DateText.TryRead(text, Today, out var date, out _));
        Assert.Equal(DateOnly.Parse(expected), date);
    }

    [Theory]
    [InlineData("no date")]
    [InlineData("No due date")]
    [InlineData("none")]
    public void ReadsNoDate(string text)
    {
        Assert.True(DateText.TryRead(text, Today, out var date, out _));
        Assert.Null(date);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("soon")]
    [InlineData("31 feb")]
    [InlineData("ju 4")]
    [InlineData("foo 12 jan")]
    [InlineData("next")]
    [InlineData("2026-13-01")]
    [InlineData("32/1")]
    [InlineData("Mon 11 Dec 2026")]
    [InlineData("wed 12 jan")]
    [InlineData("１２ jan")]
    [InlineData("in ٣ days")]
    [InlineData("٢٠٢٦-١٢-٢٥")]
    public void RefusesWhatItDoesNotRead(string text)
    {
        Assert.False(DateText.TryRead(text, Today, out var date, out var why));
        Assert.Null(date);
        Assert.Equal(DateText.Refusal, why);
    }

    /// <summary>Nudge writes dates day first and Todoist reads them as
    /// the owner's settings say, so a date that reads both ways asks
    /// for the month in words.</summary>
    [Fact]
    public void RefusesASlashedDateThatReadsBothWays()
    {
        Assert.False(DateText.TryRead("3/4", Today, out var date, out var why));
        Assert.Null(date);
        Assert.Equal(DateText.Ambiguous, why);
    }

    /// <summary>The box opens holding the chosen date with its year,
    /// so Enter on it keeps that date, even a past one.</summary>
    [Fact]
    public void ReadsBackWhatTheBoxShows()
    {
        foreach (var offset in new[] { -400, -2, 0, 1, 30, 400 })
        {
            var day = Today.AddDays(offset);
            var shown = day.ToString(
                "ddd d MMM yyyy",
                System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(DateText.TryRead(shown, Today, out var read, out _));
            Assert.Equal(day, read);
        }
    }

    [Theory]
    [InlineData("9", "09:00:00")]
    [InlineData("9am", "09:00:00")]
    [InlineData("9 AM", "09:00:00")]
    [InlineData("9 pm", "21:00:00")]
    [InlineData("9p", "21:00:00")]
    [InlineData("12am", "00:00:00")]
    [InlineData("12pm", "12:00:00")]
    [InlineData("9:30", "09:30:00")]
    [InlineData("9.30pm", "21:30:00")]
    [InlineData("21:30", "21:30:00")]
    [InlineData("21:30:15", "21:30:15")]
    [InlineData("noon", "12:00:00")]
    [InlineData("midnight", "00:00:00")]
    public void ReadsATime(
        string text,
        string expected)
    {
        Assert.True(TimeText.TryRead(text, out var time));
        Assert.Equal(TimeOnly.Parse(expected), time);
    }

    [Theory]
    [InlineData("no time")]
    [InlineData("None")]
    public void ReadsNoTime(string text)
    {
        Assert.True(TimeText.TryRead(text, out var time));
        Assert.Null(time);
    }

    /// <summary>As in Todoist, four digits with no colon are not a
    /// time.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("1300")]
    [InlineData("13pm")]
    [InlineData("0am")]
    [InlineData("24:00")]
    [InlineData("9:60")]
    [InlineData("9:5")]
    [InlineData("later")]
    [InlineData("９am")]
    [InlineData("٩:٣٠")]
    public void RefusesWhatIsNotATime(string text)
    {
        Assert.False(TimeText.TryRead(text, out var time));
        Assert.Null(time);
    }
}
