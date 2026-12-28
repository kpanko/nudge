using System.Text.Json.Nodes;
using AngleSharp.Html.Dom;
using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The pages in plain words, on invented data. The clock is at 23:30
/// on Friday 13 November 2026 in New York, the owner's zone, when it
/// is already the 14th in UTC. Form values stay ISO, and a rule that
/// is no preset survives every form. The item page is edited in
/// place: its sections are saved as its circuit saves them (see
/// ItemInPlace), and a refusal is the write's answer, which the page
/// shows under the section.
/// </summary>
public sealed class PlainLanguagePageTests : IAsyncLifetime
{
    private const string NoPresetRule = "FREQ=MONTHLY;BYMONTHDAY=1,15";

    private static readonly DateTimeOffset Now =
        new(2026, 11, 14, 4, 30, 0, TimeSpan.Zero);

    private readonly WebUiHost _host = new(now: Now);

    private readonly ItemInPlace _inPlace;

    public PlainLanguagePageTests()
    {
        _inPlace = new ItemInPlace(_host);
    }

    public async Task InitializeAsync()
    {
        await _host.SignInAsync();
    }

    public Task DisposeAsync()
    {
        _host.Dispose();
        return Task.CompletedTask;
    }

    private Task<Guid> RepeatingAsync(string rule)
    {
        return _host.CreateItemAsync(
            """
            {"title":"Water the ferns","list":"nextAction",
             "due":{"date":"2026-11-13"},
             "repeat":{"rule":"RULE","mode":"fixedSchedule"}}
            """.Replace("RULE", rule, StringComparison.Ordinal));
    }

    private Task<Guid> DueAsync(string due)
    {
        return _host.CreateItemAsync(
            "{\"title\":\"Meet the builder\",\"due\":{" + due + "}}");
    }

    private async Task<JsonNode> ItemAsync(Guid id)
    {
        return JsonNode.Parse((await _host.ItemJsonAsync(id))!)!;
    }

    private async Task<string> RuleAsync(Guid id)
    {
        return (await ItemAsync(id))["repeat"]!["rule"]!.GetValue<string>();
    }

    private async Task<List<int>> OffsetsAsync(Guid id)
    {
        return (await ItemAsync(id))["reminders"]!
            .AsArray()
            .Select(r => r!["offsetMinutes"]!.GetValue<int>())
            .ToList();
    }

    private static string SelectedPreset(UiPage page)
    {
        var select = page.Document
            .QuerySelector("select[name=preset]") as IHtmlSelectElement;
        return select!.Options.First(o => o.IsSelected).Value;
    }

    private static string Value(
        UiPage page,
        string name)
    {
        var input = page.Document.QuerySelector($"input[name={name}]");
        return ((IHtmlInputElement)input!).Value;
    }

    // It is the 13th in New York and already the 14th in UTC.
    [Theory]
    [InlineData("2026-11-13", "due Today")]
    [InlineData("2026-11-14", "due Tomorrow")]
    [InlineData("2026-11-12", "due Yesterday")]
    [InlineData("2026-11-27", "due Fri 27 Nov")]
    [InlineData("2027-02-05", "due Fri 5 Feb 2027")]
    public async Task DueDates_ReadInTheOwnersDay(
        string date,
        string expected)
    {
        var id = await DueAsync($"\"date\":\"{date}\"");

        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        Assert.Contains(expected, page.Texts(".fact"));
    }

    [Fact]
    public async Task DueTime_IsShownWithTheDay()
    {
        await DueAsync("\"date\":\"2026-11-13\",\"time\":\"14:30\"");

        var page = await UiPage.OpenAsync(_host, "/inbox");

        Assert.Contains("due Today 14:30", page.Texts(".fact"));
    }

    [Fact]
    public async Task DurationAndDeadline_AreShownOnRowsAndTheItemPage()
    {
        var id = await _host.CreateItemAsync(
            """
            {"title":"File the report","list":"nextAction",
             "duration":90,"deadline":"2026-11-12"}
            """);

        var list = await UiPage.OpenAsync(_host, "/next");
        var item = await UiPage.OpenAsync(_host, $"/items/{id}");

        Assert.Contains("1h 30m", list.Texts(".fact.duration"));
        Assert.Contains(
            "deadline Yesterday",
            list.Texts(".fact.deadline.overdue"));
        Assert.Equal("1h 30m", item.Section("duration")["duration"]);
        Assert.Equal("2026-11-12", item.Section("deadline")["deadline"]);
    }

    [Fact]
    public async Task FormValues_StayIso()
    {
        var id = await RepeatingAsync("FREQ=WEEKLY;BYDAY=FR");
        await _host.ApiAsync(
            "PUT",
            $"/api/items/{id}/due",
            """{"date":"2026-11-27","time":"09:05:07"}""");
        await _host.ApiAsync(
            "PATCH",
            $"/api/items/{id}",
            """{"deferUntil":"2026-11-20"}""");

        var item = await UiPage.OpenAsync(_host, $"/items/{id}");
        var list = await UiPage.OpenAsync(_host, "/waiting");
        var next = await UiPage.OpenAsync(_host, "/next");

        Assert.Equal("2026-11-27", item.Section("due")["date"]);
        Assert.Equal("09:05:07", item.Section("due")["time"]);
        Assert.Equal("2026-11-20", item.Section("defer")["deferUntil"]);
        Assert.Equal("2026-11-13", item.Section("complete")["occurrence"]);
        Assert.Empty(list.Texts("li.item > a"));
        Assert.Empty(next.Texts("li.item > a"));
    }

    // In a list whose rows post their forms, the waiting list; the
    // views that update in place keep the occurrence in the page's
    // state rather than in a field.
    [Fact]
    public async Task ListOccurrence_StaysIso_UnderAPlainDueDate()
    {
        var id = await RepeatingAsync("FREQ=WEEKLY;BYDAY=FR");
        await _host.ApiAsync(
            "PATCH",
            $"/api/items/{id}",
            """{"list":"waitingFor"}""");

        // The waiting list's rows post their forms; Today updates in
        // place.
        var list = await UiPage.OpenAsync(_host, "/waiting");
        var today = await UiPage.OpenAsync(_host, "/today");

        Assert.Equal(
            "2026-11-13",
            list.Fields($"complete-{id:N}")["occurrence"]);
        Assert.Contains("due Today", list.Texts(".fact"));
        Assert.Contains("due Today", today.Texts(".fact"));
    }

    [Fact]
    public async Task Repeat_IsDescribed_WithItsMode()
    {
        await RepeatingAsync("FREQ=WEEKLY;INTERVAL=2;BYDAY=FR");

        var page = await UiPage.OpenAsync(_host, "/next");

        Assert.Contains(
            "Every 2 weeks on Friday, on a fixed schedule",
            page.Texts(".fact"));
    }

    [Fact]
    public async Task Repeat_ThatCannotBeDescribed_ShowsTheRawRule()
    {
        await RepeatingAsync(NoPresetRule);

        var page = await UiPage.OpenAsync(_host, "/next");

        Assert.Contains(
            $"{NoPresetRule} (on a fixed schedule)",
            page.Texts(".fact"));
    }

    [Fact]
    public async Task RuleThatIsNoPreset_ShowsAsCustom_WithTheRuleIntact()
    {
        var id = await RepeatingAsync(NoPresetRule);

        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        Assert.Equal(RepeatPresets.Custom, SelectedPreset(page));
        Assert.Equal(NoPresetRule, Value(page, "rule"));
        Assert.NotNull(page.Document.QuerySelector("details[open] input[name=rule]"));
    }

    // The item is due on a Friday; the rule falls on a Monday.
    [Fact]
    public async Task WeeklyRuleOnAnotherDay_ShowsAsItsPreset_NotCustom()
    {
        const string rule = "FREQ=WEEKLY;BYDAY=MO";
        var id = await RepeatingAsync(rule);

        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        Assert.Equal("weekly-MO", SelectedPreset(page));
        Assert.Contains(
            "Every week on Monday",
            page.Texts("select[name=preset] option"));
        Assert.Null(
            page.Document.QuerySelector(
                "details.organize[open] input[name=rule]"));

        var result = await _inPlace.SubmitAsync(page, "repeat");

        Assert.Null(result.Error);
        Assert.Equal(rule, await RuleAsync(id));
    }

    [Fact]
    public async Task CustomRule_LinksToTheRuleReference()
    {
        var id = await RepeatingAsync(NoPresetRule);

        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        var link = page.Document.QuerySelector(
            "form[data-section=repeat] details a[href*='icalendar.org']");
        Assert.NotNull(link);
        Assert.Equal("_blank", link.GetAttribute("target"));
    }

    [Fact]
    public async Task RuleThatIsNoPreset_SavedAsShown_IsUnchanged()
    {
        var id = await RepeatingAsync(NoPresetRule);
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        var result = await _inPlace.SubmitAsync(page, "repeat");

        Assert.Null(result.Error);
        Assert.Equal(NoPresetRule, await RuleAsync(id));
    }

    [Fact]
    public async Task RuleThatIsNoPreset_SurvivesTheOtherForms()
    {
        var id = await RepeatingAsync(NoPresetRule);

        foreach (var (form, fields) in new (string, (string, string?)[])[]
        {
            ("notes", [("notes", "Invented note")]),
            ("defer", [("deferUntil", "2026-11-14")]),
            ("due", [("date", "2026-11-16")]),
            ("add-reminder", []),
        })
        {
            var page = await UiPage.OpenAsync(_host, $"/items/{id}");
            var result = await _inPlace.SubmitAsync(page, form, fields);
            Assert.True(result.Error is null, form);
            Assert.Equal(NoPresetRule, await RuleAsync(id));
        }

        Assert.Equal(
            "2026-11-16",
            (await ItemAsync(id))["due"]!["date"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("daily", "FREQ=DAILY")]
    [InlineData("weekdays", "FREQ=DAILY;BYDAY=MO,TU,WE,TH,FR")]
    [InlineData("weekly-FR", "FREQ=WEEKLY;BYDAY=FR")]
    [InlineData("2-weeks-FR", "FREQ=WEEKLY;INTERVAL=2;BYDAY=FR")]
    [InlineData("monthly", "FREQ=MONTHLY")]
    [InlineData("3-months", "FREQ=MONTHLY;INTERVAL=3")]
    [InlineData("6-months", "FREQ=MONTHLY;INTERVAL=6")]
    [InlineData("yearly", "FREQ=YEARLY")]
    public async Task Preset_WritesItsRule(
        string preset,
        string rule)
    {
        var id = await DueAsync("\"date\":\"2026-11-13\"");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        var result = await _inPlace.SubmitAsync(page, "repeat", ("preset", preset));

        Assert.Null(result.Error);
        Assert.Equal(rule, await RuleAsync(id));
        var after = await UiPage.OpenAsync(_host, $"/items/{id}");
        Assert.Equal(preset, SelectedPreset(after));
    }

    [Fact]
    public async Task WeekdayPresets_AreOnTheDueDatesWeekday()
    {
        // Monday 16 November.
        var id = await DueAsync("\"date\":\"2026-11-16\"");

        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        Assert.Contains("Every week on Monday", page.Texts("select[name=preset] option"));
        await _inPlace.SubmitAsync(page, "repeat", ("preset", "weekly-MO"));
        Assert.Equal("FREQ=WEEKLY;BYDAY=MO", await RuleAsync(id));
    }

    // The refusal shown under its field on the page:
    // ItemDetailsTests.RuleTypedUnderAPreset_IsRefusedUnderItsField.
    [Fact]
    public async Task RuleTypedUnderAPreset_IsRefused_AndNothingChanges()
    {
        var id = await RepeatingAsync("FREQ=WEEKLY;BYDAY=FR");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        var result = await _inPlace.SubmitAsync(page, "repeat", ("rule", "FREQ=DAILY"));

        Assert.Contains("Choose Custom", result.Error, StringComparison.Ordinal);
        Assert.Equal("FREQ=WEEKLY;BYDAY=FR", await RuleAsync(id));
    }

    // ItemEdits refuses a repeat with no choice of how often. The page
    // itself never sends one: ItemDetailsTests.NoChoice_SendsNothing_
    // AndShowsNoRefusal checks what it does instead.
    [Fact]
    public async Task NoChoice_IsRefused()
    {
        var id = await DueAsync("\"date\":\"2026-11-13\"");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        var result = await _inPlace.SubmitAsync(page, "repeat");

        Assert.Contains("how often", result.Error, StringComparison.Ordinal);
        Assert.Null((await ItemAsync(id))["repeat"]);
    }

    [Theory]
    [InlineData("day-0900", 540, "09:00 on the due day (Fri 20 Nov 09:00)")]
    [InlineData(
        "day-before-1800",
        -360,
        "18:00 the day before (Thu 19 Nov 18:00)")]
    public async Task ReminderPreset_WithNoDueTime_CountsFromMidnight(
        string preset,
        int offset,
        string words)
    {
        var id = await DueAsync("\"date\":\"2026-11-20\"");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        await _inPlace.SubmitAsync(page, "add-reminder", ("reminder", preset));

        Assert.Equal([offset], await OffsetsAsync(id));
        var after = await UiPage.OpenAsync(_host, $"/items/{id}");
        Assert.Contains(
            after.Texts("section.group li"),
            text => text.StartsWith(words, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(
        "day-0900",
        -300,
        "5 hours before the due time (Fri 20 Nov 09:00)")]
    [InlineData(
        "day-before-1800",
        -1200,
        "20 hours before the due time (Thu 19 Nov 18:00)")]
    [InlineData(
        "30-before",
        -30,
        "30 minutes before the due time (Fri 20 Nov 13:30)")]
    [InlineData("60-before", -60, "1 hour before the due time (Fri 20 Nov 13:00)")]
    public async Task ReminderPreset_WithADueTime_CountsFromIt(
        string preset,
        int offset,
        string words)
    {
        var id = await DueAsync("\"date\":\"2026-11-20\",\"time\":\"14:00\"");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        await _inPlace.SubmitAsync(page, "add-reminder", ("reminder", preset));

        Assert.Equal([offset], await OffsetsAsync(id));
        var after = await UiPage.OpenAsync(_host, $"/items/{id}");
        Assert.Contains(
            after.Texts("section.group li"),
            text => text.StartsWith(words, StringComparison.Ordinal));
    }

    // The page was opened before the due time changed: the preset
    // still means what its label said.
    [Fact]
    public async Task ReminderPreset_FromAStalePage_UsesTheCurrentDueTime()
    {
        var id = await DueAsync("\"date\":\"2026-11-20\",\"time\":\"14:00\"");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");
        await _host.ApiAsync(
            "PUT",
            $"/api/items/{id}/due",
            """{"date":"2026-11-20","time":"10:00"}""");

        await _inPlace.SubmitAsync(page, "add-reminder", ("reminder", "day-0900"));

        Assert.Equal([-60], await OffsetsAsync(id));
    }

    [Fact]
    public async Task ClockPreset_OnADueTimeWithSeconds_IsNotOffered()
    {
        var id = await DueAsync("\"date\":\"2026-11-20\",\"time\":\"14:00:30\"");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        Assert.DoesNotContain(
            "09:00 on the due day",
            page.Texts("select[name=reminder] option"));
        var result = await _inPlace.SubmitAsync(
            page,
            "add-reminder",
            ("reminder", "day-0900"));

        Assert.NotNull(result.Error);
        Assert.Empty(await OffsetsAsync(id));
    }

    [Fact]
    public async Task CustomMinutes_AreWritten()
    {
        var id = await DueAsync("\"date\":\"2026-11-20\",\"time\":\"14:00\"");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        await _inPlace.SubmitAsync(
            page,
            "add-reminder",
            ("reminder", ReminderPresets.Custom),
            ("offsetMinutes", "-45"));

        Assert.Equal([-45], await OffsetsAsync(id));
    }

    // The refusal shown under its field on the page:
    // ItemDetailsTests.MinutesTypedUnderAPreset_AreRefusedUnderTheirField.
    [Fact]
    public async Task MinutesTypedUnderAPreset_AreRefused()
    {
        var id = await DueAsync("\"date\":\"2026-11-20\"");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        var result = await _inPlace.SubmitAsync(
            page,
            "add-reminder",
            ("offsetMinutes", "120"));

        Assert.Contains("Choose Custom", result.Error, StringComparison.Ordinal);
        Assert.Empty(await OffsetsAsync(id));
    }

    // The second named M1 regression, through the plain-language
    // fields, saved in place.
    [Fact]
    public async Task Rescheduling_KeepsTheRepeatRule()
    {
        var id = await RepeatingAsync("FREQ=WEEKLY;BYDAY=FR");
        var page = await UiPage.OpenAsync(_host, $"/items/{id}");

        await _inPlace.SubmitAsync(page, "due", ("date", "2026-11-17"));

        Assert.Equal("FREQ=WEEKLY;BYDAY=FR", await RuleAsync(id));
        Assert.Equal(
            "2026-11-17",
            (await ItemAsync(id))["due"]!["date"]!.GetValue<string>());
    }

    [Fact]
    public async Task Notifications_AndChanges_ReadInWords()
    {
        await _host.CreateItemAsync(
            """
            {"title":"Fired this morning","due":{"date":"2026-11-13"},
             "reminders":[{"offsetMinutes":540}]}
            """);

        var notifications = await UiPage.OpenAsync(_host, "/notifications");
        var changes = await UiPage.OpenAsync(_host, "/changes");

        Assert.Contains("reminded Today 09:00", notifications.Texts(".fact"));
        var when = changes.Document
            .QuerySelector("table.changes tbody td:nth-child(2)")!
            .TextContent
            .Trim();
        Assert.Equal("Today 23:30", when);
    }
}
