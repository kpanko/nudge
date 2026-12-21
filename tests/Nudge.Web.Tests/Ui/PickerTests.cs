using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Nudge.Web.Components.InPlace;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The date and time pickers on their own, rendered with bUnit on a
/// Wednesday, 9 Dec 2026, in the owner's zone: what they show, and
/// the text each choice hands to the page's save. The browser tests
/// (Nudge.Web.UiTests, PickerTests) drive them in the pages.
/// </summary>
public sealed class PickerTests : IDisposable
{
    private static readonly KeyboardEventArgs Enter = new() { Key = "Enter" };

    private readonly BunitContext _context = new();
    private readonly List<string> _saved = [];

    public PickerTests()
    {
        var zone = OwnerTimeZone.From(
            new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        [OwnerTimeZone.Setting] = "America/New_York",
                    })
                .Build(),
            new HostingEnvironment
            {
                EnvironmentName = Environments.Production,
            });
        _context.Services.AddSingleton<TimeProvider>(
            new FixedClock(
                new DateTimeOffset(2026, 12, 9, 15, 0, 0, TimeSpan.Zero)));
        _context.Services.AddSingleton(zone);
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    public void Dispose()
    {
        _context.Dispose();
    }

    private Task Save(string text)
    {
        _saved.Add(text);
        return Task.CompletedTask;
    }

    private IRenderedComponent<DateField> Date(
        string value,
        bool disabled = false,
        bool clearable = true)
    {
        var field = _context.Render<DateField>(p => p
            .Add(f => f.Name, "date")
            .Add(f => f.Value, value)
            .Add(f => f.Label, "Due date")
            .Add(f => f.Disabled, disabled)
            .Add(f => f.Clearable, clearable)
            .Add(f => f.Changed, Save));
        if (!disabled)
        {
            field.Find(".picker-button").Click();
        }

        return field;
    }

    private IRenderedComponent<TimeField> Time(string value)
    {
        return _context.Render<TimeField>(p => p
            .Add(f => f.Name, "time")
            .Add(f => f.Value, value)
            .Add(f => f.Label, "Due time")
            .Add(f => f.Changed, Save));
    }

    private static string Shown(IRenderedComponent<DateField> field)
    {
        return field.Find(".calendar-head .month").TextContent.Trim();
    }

    /// <summary>A list draws a closed menu on every row, so the
    /// month is drawn only once the picker is opened.</summary>
    [Fact]
    public void TheCalendar_IsDrawnOnlyOnceOpened()
    {
        var field = _context.Render<DateField>(p => p
            .Add(f => f.Name, "date")
            .Add(f => f.Value, "2026-12-24")
            .Add(f => f.Label, "Due date")
            .Add(f => f.Changed, Save));
        Assert.Empty(field.FindAll(".calendar"));
        Assert.NotEmpty(field.FindAll(".choices > button"));

        field.Find(".picker-button").Click();

        Assert.Single(field.FindAll(".calendar"));
    }

    [Fact]
    public void ShowsTheDateInWords_AndKeepsTheFormValue()
    {
        var field = Date("2026-12-11");

        Assert.Equal(
            "Fri 11 Dec",
            field.Find(".picker-button > span").TextContent);
        Assert.Equal(
            "Due date: Fri 11 Dec",
            field.Find(".picker-button").GetAttribute("aria-label"));
        var hidden = field.Find("input[type=hidden]");
        Assert.Equal("date", hidden.GetAttribute("name"));
        Assert.Equal("2026-12-11", hidden.GetAttribute("value"));

        Assert.Equal("Today", Date("2026-12-09")
            .Find(".picker-button > span").TextContent);
        var empty = Date("");
        Assert.Equal(
            "No date",
            empty.Find(".picker-button > span").TextContent);
        Assert.Contains("empty", empty.Find(".picker-button").ClassList);
    }

    [Fact]
    public void TheCalendar_StartsOnSunday_MarksTodayAndTheChosenDay()
    {
        var field = Date("2026-12-24");

        Assert.Equal("December 2026", Shown(field));
        Assert.Equal(
            ["Su", "Mo", "Tu", "We", "Th", "Fr", "Sa"],
            field.FindAll(".weekday").Select(w => w.TextContent));
        // 1 Dec 2026 is a Tuesday: two empty cells before it.
        Assert.Equal(2, field.FindAll(".calendar-grid .blank").Count);
        Assert.Equal(31, field.FindAll("[data-day]").Count);

        var today = field.Find("[data-day='2026-12-09']");
        Assert.Equal("date", today.GetAttribute("aria-current"));
        Assert.Contains("today", today.ClassList);
        Assert.Contains(
            "past",
            field.Find("[data-day='2026-12-08']").ClassList);

        var chosen = field.Find("[data-day='2026-12-24']");
        Assert.Contains("chosen", chosen.ClassList);
        Assert.Equal(
            "Thursday 24 December 2026, chosen",
            chosen.GetAttribute("aria-label"));
        Assert.Equal(
            "Wednesday 23 December 2026",
            field.Find("[data-day='2026-12-23']").GetAttribute("aria-label"));

        // Only the chosen day is reached by Tab; the arrows do the rest.
        Assert.Equal(
            ["2026-12-24"],
            field.FindAll("[data-day][tabindex='0']")
                .Select(d => d.GetAttribute("data-day")));
    }

    [Fact]
    public void ADay_InAnotherMonth_IsSaved_AsAFormValue()
    {
        var field = Date("2026-12-24");

        field.Find(".month-step[data-step='1']").Click();
        Assert.Equal("January 2027", Shown(field));
        // 1 Jan 2027 is a Friday.
        Assert.Equal(5, field.FindAll(".calendar-grid .blank").Count);
        field.Find("[data-day='2027-01-05']").Click();

        Assert.Equal(["2027-01-05"], _saved);
    }

    [Fact]
    public void Opening_GoesBackToTheChosenMonth_AndTheBoxHoldsTheDate()
    {
        var field = Date("2026-12-24");
        field.Find(".month-step[data-step='-1']").Click();
        field.Find(".month-step[data-step='-1']").Click();
        Assert.Equal("October 2026", Shown(field));

        field.Find(".picker-button").Click();

        Assert.Equal("December 2026", Shown(field));
        Assert.Equal(
            "Thu 24 Dec 2026",
            field.Find(".picker-typed").GetAttribute("value"));
    }

    [Fact]
    public void QuickChoices_ShowTheirDays_AndSaveThem()
    {
        var field = Date("2026-12-24");

        var choices = field.FindAll(".choices > button")
            .Select(b => System.Text.RegularExpressions.Regex.Replace(
                b.TextContent.Trim(),
                @"\s+",
                " "));
        Assert.Equal(
            [
                "Today Wed 9 Dec",
                "Tomorrow Thu 10 Dec",
                "This weekend Sat 12 Dec",
                "Next week Mon 14 Dec",
                "No date",
            ],
            choices);

        field.FindAll(".choices > button")[1].Click();
        field.FindAll(".choices > button")[4].Click();

        Assert.Equal(["2026-12-10", ""], _saved);
    }

    [Fact]
    public void NoDate_IsOfferedOnlyWhereTheFieldMayBeCleared()
    {
        var field = Date("2026-12-24", clearable: false);

        Assert.DoesNotContain(
            field.FindAll(".choices > button"),
            b => b.TextContent.Contains("No date"));

        field.Find(".picker-typed").Input("no date");
        field.Find(".picker-typed").KeyDown(Enter);

        Assert.Empty(_saved);
        Assert.NotNull(field.Find(".date-panel .error"));
    }

    [Fact]
    public void TypedWords_OnEnter_AreSaved_AndClose()
    {
        var field = Date("2026-12-24");

        field.Find(".picker-typed").Input("next friday");
        Assert.Empty(_saved);
        field.Find(".picker-typed").KeyDown(new KeyboardEventArgs
        {
            Key = "a",
        });
        Assert.Empty(_saved);
        field.Find(".picker-typed").KeyDown(Enter);

        Assert.Equal(["2026-12-18"], _saved);
        var hide = Assert.Single(
            _context.JSInterop.Invocations,
            i => i.Identifier == "nudgePicker.hide");
        Assert.Equal(
            field.Find("[popover]").GetAttribute("id"),
            hide.Arguments[0]);
    }

    [Fact]
    public void WordsItDoesNotRead_AreRefused_AndNothingIsSaved()
    {
        var field = Date("2026-12-24");

        field.Find(".picker-typed").Input("someday soon");
        field.Find(".picker-typed").KeyDown(Enter);

        Assert.Empty(_saved);
        Assert.Equal(
            Nudge.Web.Components.DateText.Refusal,
            field.Find(".date-panel .error").TextContent);
        Assert.Empty(_context.JSInterop.Invocations);

        // Opening it again starts afresh.
        field.Find(".picker-button").Click();
        Assert.Empty(field.FindAll(".date-panel .error"));
    }

    [Fact]
    public void Disabled_TheButtonAndChoicesAre_AndNothingIsSaved()
    {
        var field = Date("2026-12-24", disabled: true);

        Assert.True(field.Find(".picker-button").HasAttribute("disabled"));
        Assert.All(
            field.FindAll("[popover] button, [popover] input"),
            e => Assert.True(e.HasAttribute("disabled")));
        field.Find(".picker-typed").Input("tomorrow");
        field.Find(".picker-typed").KeyDown(Enter);

        Assert.Empty(_saved);
    }

    [Fact]
    public void TheTime_ShowsItsSecondsOnlyWhenItHasSome()
    {
        var plain = Time("09:30");
        Assert.Equal("09:30", plain.Find(".picker-button > span").TextContent);

        var seconds = Time("09:30:45");
        Assert.Equal(
            "09:30:45",
            seconds.Find(".picker-button > span").TextContent);
        Assert.Equal(
            "09:30:45",
            seconds.Find("input[type=hidden][name=time]")
                .GetAttribute("value"));

        var none = Time("");
        Assert.Equal("Time", none.Find(".picker-button > span").TextContent);
        Assert.Empty(none.FindAll(".choices"));
    }

    [Fact]
    public void TheTimeList_HoldsEveryQuarterHour_AndSavesAChoice()
    {
        var field = Time("09:30");

        var times = field.FindAll(".time-list > button");
        Assert.Equal(96, times.Count);
        Assert.Equal("00:00", times[0].GetAttribute("data-time"));
        Assert.Equal("23:45", times[^1].GetAttribute("data-time"));
        Assert.Equal(
            ["09:30"],
            field.FindAll(".time-list > .chosen")
                .Select(t => t.GetAttribute("data-time")));

        field.Find(".time-list > [data-time='14:15']").Click();
        field.Find(".choices > button").Click();

        Assert.Equal(["14:15", ""], _saved);
    }

    [Fact]
    public void ATypedTime_OnEnter_IsSaved_AndBadOnesAreRefused()
    {
        var field = Time("");
        field.Find(".picker-button").Click();

        field.Find(".picker-typed").Input("1300");
        field.Find(".picker-typed").KeyDown(Enter);
        Assert.Empty(_saved);
        Assert.Equal(
            Nudge.Web.Components.TimeText.Refusal,
            field.Find(".time-menu .error").TextContent);

        field.Find(".picker-typed").Input("9:15:30pm");
        field.Find(".picker-typed").KeyDown(Enter);

        Assert.Equal(["21:15:30"], _saved);
        Assert.Empty(field.FindAll(".time-menu .error"));
    }

    /// <summary>The day or time already chosen, picked again or left
    /// in the box and Entered, closes the picker and saves nothing:
    /// the time's save has no check of its own.</summary>
    [Fact]
    public void TheChoiceAlreadyMade_SavesNothing()
    {
        var date = Date("2026-12-24");
        date.Find("[data-day='2026-12-24']").Click();
        date.Find(".picker-button").Click();
        date.Find(".picker-typed").KeyDown(Enter);

        var time = Time("09:30:45");
        time.Find(".picker-button").Click();
        time.Find(".picker-typed").KeyDown(Enter);
        var nine = Time("09:30");
        nine.Find(".time-list > [data-time='09:30']").Click();

        Assert.Empty(_saved);
    }

    /// <summary>Enter that ends a word being composed (an input
    /// method's) is not a choice.</summary>
    [Fact]
    public void EnterWhileComposing_IsNotAChoice()
    {
        var field = Date("");
        field.Find(".picker-typed").Input("tomorrow");
        field.Find(".picker-typed").KeyDown(new KeyboardEventArgs
        {
            Key = "Enter",
            IsComposing = true,
        });

        Assert.Empty(_saved);
    }

    [Fact]
    public void Opening_ATime_PutsItInTheBox()
    {
        var field = Time("07:05:09");

        field.Find(".picker-button").Click();

        Assert.Equal(
            "07:05:09",
            field.Find(".picker-typed").GetAttribute("value"));
    }
}
