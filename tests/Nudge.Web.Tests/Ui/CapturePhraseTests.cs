using Nudge.Core;
using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>The date words a capture understands.</summary>
public sealed class CapturePhraseTests : IAsyncLifetime
{
    // A Monday.
    private static readonly DateOnly Today = new(2026, 11, 23);

    private readonly WebUiHost _host = new();

    public async Task InitializeAsync()
    {
        await _host.SignInAsync();
    }

    public Task DisposeAsync()
    {
        _host.Dispose();
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("every day", "FREQ=DAILY", "2026-11-23")]
    [InlineData(
        "every weekday",
        "FREQ=DAILY;BYDAY=MO,TU,WE,TH,FR",
        "2026-11-23")]
    [InlineData("every friday", "FREQ=WEEKLY;BYDAY=FR", "2026-11-27")]
    [InlineData("EVERY  Friday", "FREQ=WEEKLY;BYDAY=FR", "2026-11-27")]
    [InlineData("every monday", "FREQ=WEEKLY;BYDAY=MO", "2026-11-23")]
    [InlineData("every sunday", "FREQ=WEEKLY;BYDAY=SU", "2026-11-29")]
    [InlineData("every week", "FREQ=WEEKLY;BYDAY=MO", "2026-11-23")]
    [InlineData(
        "every week on friday",
        "FREQ=WEEKLY;BYDAY=FR",
        "2026-11-27")]
    [InlineData(
        "every 2 weeks on friday",
        "FREQ=WEEKLY;INTERVAL=2;BYDAY=FR",
        "2026-11-27")]
    [InlineData("every month", "FREQ=MONTHLY", "2026-11-23")]
    [InlineData("every 3 months", "FREQ=MONTHLY;INTERVAL=3", "2026-11-23")]
    [InlineData("every 6 months", "FREQ=MONTHLY;INTERVAL=6", "2026-11-23")]
    [InlineData("every year", "FREQ=YEARLY", "2026-11-23")]
    public void Repeats_AreReadFromTheStart(
        string phrase,
        string rule,
        string start)
    {
        var read = CapturePhrase.Read($"{phrase} eat a snack", Today);

        Assert.Equal("eat a snack", read.Title);
        Assert.Null(read.Due);
        Assert.Equal(rule, read.Repeat!.Rule);
        Assert.Equal(RecurrenceMode.FixedSchedule, read.Repeat.Mode);
        Assert.Equal(DateOnly.Parse(start), read.Repeat.Start);
    }

    // From a Saturday the first Friday is six days on, and the two
    // weeks count from it rather than from the week of the capture.
    [Fact]
    public void EveryTwoWeeks_StartsOnTheNextOfThatDay()
    {
        var saturday = new DateOnly(2026, 11, 28);

        var read = CapturePhrase.Read(
            "every 2 weeks on friday pay rent",
            saturday);

        Assert.Equal(new DateOnly(2026, 12, 4), read.Repeat!.Start);
    }

    // A weekday series never starts on a day its rule leaves out.
    [Theory]
    [InlineData(2026, 11, 28, 2026, 11, 30)]
    [InlineData(2026, 11, 29, 2026, 11, 30)]
    [InlineData(2026, 11, 25, 2026, 11, 25)]
    public void EveryWeekday_StartsOnAWeekday(
        int year,
        int month,
        int day,
        int startYear,
        int startMonth,
        int startDay)
    {
        var start = new DateOnly(startYear, startMonth, startDay);
        var today = new DateOnly(year, month, day);

        var read = CapturePhrase.Read("every weekday standup", today);
        var atTheEnd = CapturePhrase.Read("standup every weekday", today);

        Assert.Equal(start, read.Repeat!.Start);
        Assert.Equal(start, atTheEnd.Repeat!.Start);
        Assert.Equal("standup", atTheEnd.Title);
    }

    [Theory]
    [InlineData("today", "2026-11-23")]
    [InlineData("Tomorrow", "2026-11-24")]
    [InlineData("friday", "2026-11-27")]
    [InlineData("monday", "2026-11-23")]
    [InlineData("sunday", "2026-11-29")]
    public void OneOffDates_AreReadFromTheStart(
        string word,
        string date)
    {
        var read = CapturePhrase.Read($"{word} call the bank", Today);

        Assert.Equal("call the bank", read.Title);
        Assert.Equal(DateOnly.Parse(date), read.Due!.Date);
        Assert.Null(read.Due.Time);
        Assert.Null(read.Repeat);
    }

    [Theory]
    [InlineData("every day", "FREQ=DAILY", "2026-11-23")]
    [InlineData(
        "Every Weekday",
        "FREQ=DAILY;BYDAY=MO,TU,WE,TH,FR",
        "2026-11-23")]
    [InlineData("every friday", "FREQ=WEEKLY;BYDAY=FR", "2026-11-27")]
    [InlineData("every week", "FREQ=WEEKLY;BYDAY=MO", "2026-11-23")]
    [InlineData(
        "every week on friday",
        "FREQ=WEEKLY;BYDAY=FR",
        "2026-11-27")]
    [InlineData(
        "every 2  weeks\ton friday",
        "FREQ=WEEKLY;INTERVAL=2;BYDAY=FR",
        "2026-11-27")]
    [InlineData("every 6 months", "FREQ=MONTHLY;INTERVAL=6", "2026-11-23")]
    [InlineData("every year", "FREQ=YEARLY", "2026-11-23")]
    public void Repeats_AreReadFromTheEnd(
        string phrase,
        string rule,
        string start)
    {
        var read = CapturePhrase.Read($"eat a snack {phrase}", Today);

        Assert.Equal("eat a snack", read.Title);
        Assert.Null(read.Due);
        Assert.Equal(rule, read.Repeat!.Rule);
        Assert.Equal(RecurrenceMode.FixedSchedule, read.Repeat.Mode);
        Assert.Equal(DateOnly.Parse(start), read.Repeat.Start);
    }

    // At the end, a weekday may also be "on friday". An ordinary
    // title that ends in a day word is read as a date, as Todoist
    // reads it; the highlight shows it, and a backspace keeps it.
    [Theory]
    [InlineData("call the bank today", "call the bank", "2026-11-23")]
    [InlineData("Call Mom Tomorrow", "Call Mom", "2026-11-24")]
    [InlineData("call the bank friday", "call the bank", "2026-11-27")]
    [InlineData("call the bank on friday", "call the bank", "2026-11-27")]
    [InlineData("Plan for Monday", "Plan for", "2026-11-23")]
    [InlineData("x sunday", "x", "2026-11-29")]
    public void OneOffDates_AreReadFromTheEnd(
        string text,
        string title,
        string date)
    {
        var read = CapturePhrase.Read(text, Today);

        Assert.Equal(title, read.Title);
        Assert.Equal(DateOnly.Parse(date), read.Due!.Date);
        Assert.Null(read.Due.Time);
        Assert.Null(read.Repeat);
    }

    // Numbers before the words stay in the title, decimals too, as
    // Todoist reads them.
    [Theory]
    [InlineData("pay 3.5 friday", "pay 3.5")]
    [InlineData("pay 3 friday", "pay 3")]
    [InlineData("buy 2 tomorrow", "buy 2")]
    [InlineData("Pay 1,000.50 on Friday", "Pay 1,000.50")]
    public void NumbersBeforeTheWords_StayInTheTitle(
        string text,
        string title)
    {
        var read = CapturePhrase.Read(text, Today);

        Assert.Equal(title, read.Title);
        Assert.NotNull(read.Due);
        Assert.Null(read.Repeat);
    }

    // Words at the end win, and the start is left in the title, as
    // Todoist reads it: only one phrase is read.
    [Theory]
    [InlineData(
        "tomorrow call mom friday",
        "tomorrow call mom",
        "2026-11-27")]
    [InlineData("tomorrow friday", "tomorrow", "2026-11-27")]
    [InlineData(
        "friday dinner next tuesday",
        "friday dinner",
        "2026-12-01")]
    public void WordsAtBothEnds_TheEndWins(
        string text,
        string title,
        string date)
    {
        var read = CapturePhrase.Read(text, Today);

        Assert.Equal(title, read.Title);
        Assert.Equal(DateOnly.Parse(date), read.Due!.Date);
        Assert.Null(read.Repeat);
    }

    [Theory]
    [InlineData("tomorrow Call mom every week", "tomorrow Call mom")]
    [InlineData("friday call mom every week", "friday call mom")]
    [InlineData(
        "every day call mom every 2 weeks on friday",
        "every day call mom")]
    public void WordsAtBothEnds_TheEndRepeats(
        string text,
        string title)
    {
        var read = CapturePhrase.Read(text, Today);

        Assert.Equal(title, read.Title);
        Assert.Null(read.Due);
        Assert.NotNull(read.Repeat);
    }

    // "next friday" is the Friday after the coming one, as Todoist
    // reads it: typed on Saturday 5 December 2026, it gave Friday 18
    // December, not 11 December.
    [Theory]
    [InlineData("2026-12-05", "call mom next friday", "2026-12-18")]
    [InlineData("2026-12-04", "call mom next friday", "2026-12-18")]
    [InlineData("2026-12-03", "call mom next friday", "2026-12-11")]
    [InlineData("2026-12-05", "call mom next saturday", "2026-12-19")]
    [InlineData("2026-12-06", "call mom next monday", "2026-12-14")]
    [InlineData("2026-12-05", "Call Mom Next Friday", "2026-12-18")]
    [InlineData("2026-12-05", "call mom on next friday", "2026-12-18")]
    [InlineData("2026-12-05", "call mom next\t friday ", "2026-12-18")]
    // Over the end of a year.
    [InlineData("2026-12-31", "call mom next friday", "2027-01-08")]
    [InlineData("2026-12-31", "call mom next thursday", "2027-01-14")]
    [InlineData("2026-12-30", "call mom next monday", "2027-01-11")]
    [InlineData("2026-12-26", "call mom next friday", "2027-01-08")]
    [InlineData("2027-01-01", "call mom next friday", "2027-01-15")]
    public void NextWeekday_IsAWeekAfterTheComingOne(
        string today,
        string text,
        string date)
    {
        var read = CapturePhrase.Read(
            CapturePhrase.Trim(text),
            DateOnly.Parse(today));

        Assert.Equal("call mom", read.Title, ignoreCase: true);
        Assert.Equal(DateOnly.Parse(date), read.Due!.Date);
        Assert.Null(read.Due.Time);
        Assert.Null(read.Repeat);
    }

    /// <summary>Every weekday as today against every weekday named,
    /// in two weeks: the one Todoist was seen in, and one over the
    /// end of a year.</summary>
    public static TheoryData<string, DayOfWeek> EveryDayAgainstEveryDay()
    {
        var data = new TheoryData<string, DayOfWeek>();
        foreach (var monday in new[]
        {
            new DateOnly(2026, 11, 30),
            new DateOnly(2026, 12, 28),
        })
        {
            for (var i = 0; i < 7; i++)
            {
                foreach (var day in Enum.GetValues<DayOfWeek>())
                {
                    data.Add(monday.AddDays(i).ToString("O"), day);
                }
            }
        }

        return data;
    }

    // The coming day is one to seven days on, so "next" is eight to
    // fourteen: the only day of that name in that week.
    [Theory]
    [MemberData(nameof(EveryDayAgainstEveryDay))]
    public void NextWeekday_IsEightToFourteenDaysOn(
        string date,
        DayOfWeek day)
    {
        var today = DateOnly.Parse(date);
        var expected = Enumerable.Range(8, 7)
            .Select(today.AddDays)
            .Single(d => d.DayOfWeek == day);

        var read = CapturePhrase.Read(
            $"call mom next {day.ToString().ToLowerInvariant()}",
            today);

        Assert.Equal("call mom", read.Title);
        Assert.Equal(expected, read.Due!.Date);
    }

    // A line of date words alone stays a plain title, whichever way
    // it could be split: "every friday" is not "friday" with the
    // title "every".
    [Theory]
    [InlineData("every friday")]
    [InlineData("friday")]
    [InlineData("today")]
    [InlineData("every")]
    [InlineData("every fridays eat a snack")]
    [InlineData("every 5 months eat a snack")]
    [InlineData("todays errands")]
    [InlineData("on friday")]
    [InlineData("every today")]
    [InlineData("call mom on fridays")]
    [InlineData("call mom every")]
    [InlineData("call mom every 5 months")]
    [InlineData("call mom tomorrow morning")]
    [InlineData("call mom\u00A0friday")]
    [InlineData("call mom-friday")]
    [InlineData("\u00A0 friday")]
    [InlineData("\uFEFF friday")]
    // The tail of a longer date phrase is not read at the end.
    [InlineData("call mom the day after tomorrow")]
    [InlineData("call mom every other friday")]
    [InlineData("x every monday and friday")]
    [InlineData("pay every 3 weeks friday")]
    [InlineData("pay rent by friday")]
    [InlineData("call mom every next friday")]
    [InlineData("call mom next fridays")]
    [InlineData("call mom next")]
    [InlineData("next friday")]
    [InlineData("on next friday")]
    // "next friday" is read at the end only, as "on friday" is.
    [InlineData("next friday call mom")]
    // Nor is a weekday that ends a holiday's name.
    [InlineData("Shop Black Friday")]
    [InlineData("Prep for Cyber Monday")]
    [InlineData("Good Friday")]
    [InlineData("call mom easter sunday")]
    [InlineData("")]
    public void AnythingElse_IsAPlainTitle(string text)
    {
        var read = CapturePhrase.Read(text, Today);

        Assert.Equal(text, read.Title);
        Assert.Null(read.Due);
        Assert.Null(read.Repeat);
    }

    /// <summary>The words the page highlights as a date, as
    /// CaptureBox.razor.js finds them: on the text less its leading
    /// spaces and tabs, with only A to Z lowered; or null.</summary>
    private static string? Highlighted(
        string typed,
        string pattern)
    {
        var rest = typed.TrimStart(' ', '\t');
        var match = System.Text.RegularExpressions.Regex.Match(
            CapturePhrase.AsciiLower(rest),
            pattern);
        return match.Success ? rest[..match.Length] : null;
    }

    /// <summary>The words the page highlights as a date: at the end,
    /// else at the start, as CaptureBox.razor.js tries them; or null.
    /// </summary>
    private static string? Shown(string typed)
    {
        var rest = typed.TrimStart(' ', '\t');
        var words = System.Text.RegularExpressions.Regex.Match(
                CapturePhrase.AsciiLower(rest),
                CapturePhrase.EndWords)
            .Groups["words"];
        return words.Success
            ? rest.Substring(words.Index, words.Length)
            : Highlighted(typed, CapturePhrase.Words);
    }

    // The page highlights with this pattern, and the server reads the
    // text with CapturePhrase.Trim: the words highlighted must be
    // exactly the words read as a date, trailing spaces or not. No
    // words: the whole line is the title. This runs the pattern in
    // .NET only; CaptureHighlightTests types the same kind of lines
    // in the browser.
    [Theory]
    [InlineData("every friday eat a snack", "every friday")]
    [InlineData("every week on friday eat", "every week on friday")]
    [InlineData("every week on call", "every week")]
    [InlineData("every 2 weeks on monday pay", "every 2 weeks on monday")]
    [InlineData("every 3 months oil it", "every 3 months")]
    [InlineData("Tomorrow call the bank", "Tomorrow")]
    [InlineData("EVERY  Friday eat", "EVERY  Friday")]
    [InlineData("friday night dinner", "friday")]
    [InlineData("  friday night dinner  ", "friday")]
    [InlineData("every week on friday task", "every week on friday")]
    [InlineData("every week on friday ", "every week")]
    [InlineData("every week on friday  \t ", "every week")]
    [InlineData("every week on ", "every week")]
    [InlineData("eat a snack every friday", "every friday")]
    [InlineData("eat a snack every friday \t ", "every friday")]
    [InlineData("pay every 2 weeks on friday", "every 2 weeks on friday")]
    [InlineData("pay every week on Friday", "every week on Friday")]
    [InlineData("call Mom on Friday", "on Friday")]
    [InlineData("  call mom TOMORROW", "TOMORROW")]
    [InlineData("tomorrow call mom friday", "friday")]
    [InlineData("tomorrow Call mom every week", "every week")]
    [InlineData("tomorrow friday", "friday")]
    [InlineData("call mom next friday", "next friday")]
    [InlineData("call mom on Next  Friday", "on Next  Friday")]
    [InlineData("pay 3.5 friday", "friday")]
    [InlineData("next friday call mom", null)]
    [InlineData("call mom friday night", null)]
    [InlineData("every week on friday", "every week")]
    [InlineData("every 2 weeks on friday", "every 2 weeks")]
    [InlineData("call mom \u0085 friday", null)]
    [InlineData("\u0085 friday", null)]
    [InlineData("\uFEFF friday", null)]
    [InlineData("call mom every wee\u212A", null)]
    [InlineData("call mom every other friday", null)]
    [InlineData("Shop Black Friday", null)]
    [InlineData("shop black every friday", "every friday")]
    [InlineData("every friday ", null)]
    [InlineData("every friday", null)]
    [InlineData("tomorrow   ", null)]
    [InlineData("friday\t", null)]
    [InlineData("fridays off", null)]
    [InlineData("every weekly chat", null)]
    [InlineData("   ", null)]
    // Characters one side counts as white space or folds to a
    // letter, and the other does not.
    [InlineData("\u0085friday buy", null)]
    [InlineData("\uFEFFfriday buy", null)]
    [InlineData("friday \u0085", null)]
    [InlineData("friday \uFEFF", null)]
    [InlineData("friday \u00A0buy", null)]
    [InlineData("every wee\u212A buy", null)]
    [InlineData("\u212Aday off", null)]
    public void Words_AreWhatReadTakesOffTheTitle(
        string typed,
        string? words)
    {
        var shown = Shown(typed);
        var text = CapturePhrase.Trim(typed);
        var read = CapturePhrase.Read(text, Today);

        Assert.Equal(words, shown);
        if (words is null)
        {
            Assert.Equal(text, read.Title);
            Assert.Null(read.Due);
            Assert.Null(read.Repeat);
            return;
        }

        // The title is the text less the words, at whichever end they
        // were found: the end first.
        Assert.True(read.Due is not null || read.Repeat is not null);
        var title = text.EndsWith(words, StringComparison.Ordinal)
            ? text[..^words.Length]
            : text[words.Length..];
        Assert.Equal(CapturePhrase.Trim(title), read.Title);
    }

    // With only spaces after them, the words are marked as pending:
    // not a date yet, as the server reads such a line as a plain
    // title, but there to be dismissed before the title is typed.
    [Theory]
    [InlineData("friday ", "friday")]
    [InlineData("Every 3 Months ", "Every 3 Months")]
    [InlineData("tomorrow\t ", "tomorrow")]
    public void PendingWords_AreDateWordsWithNoTitleYet(
        string typed,
        string words)
    {
        Assert.Equal(words, Highlighted(typed, CapturePhrase.PendingWords));
        Assert.Null(Highlighted(typed, CapturePhrase.Words));
        Assert.Equal(
            CapturePhrase.Trim(typed),
            CapturePhrase.Read(CapturePhrase.Trim(typed), Today).Title);
    }

    [Theory]
    [InlineData("friday night dinner", "friday", true)]
    [InlineData("  Friday night dinner", "friday", true)]
    [InlineData("every week on call", "every week", true)]
    [InlineData("every week", "every week", true)]
    [InlineData("every week\tcall", "every week", true)]
    [InlineData("every weekday standup", "every week", false)]
    [InlineData("fridays off", "friday", false)]
    [InlineData("thursday night dinner", "friday", false)]
    [InlineData("friday night dinner", "", false)]
    [InlineData("friday night dinner", null, false)]
    [InlineData("friday night dinner", "  ", false)]
    [InlineData("friday", "friday", true)]
    [InlineData("plan for friday", "end:friday", true)]
    [InlineData("plan for Friday \t", "end:friday", true)]
    [InlineData("call mom every week", "end:every week", true)]
    [InlineData("call mom every weekday", "end:every week", false)]
    [InlineData("call mom today", "end:day", false)]
    [InlineData("plan for friday dinner", "end:friday", false)]
    [InlineData("end:friday", "end:friday", false)]
    [InlineData("call mom next friday", "end:next friday", true)]
    // A dismissal is of its own end only.
    [InlineData("plan for friday", "friday", false)]
    [InlineData("friday night dinner", "end:friday", false)]
    [InlineData("friday", "end:friday", false)]
    [InlineData("tomorrow plan for monday", "end:monday", true)]
    public void StillDismissed_WhileTheWordsAreAtTheirEnd(
        string text,
        string? dismissed,
        bool still)
    {
        Assert.Equal(still, CapturePhrase.StillDismissed(text, dismissed));
    }

    [Fact]
    public void Read_WithTheWordsDismissed_IsAPlainTitle()
    {
        var read = CapturePhrase.Read("friday night dinner", Today, "friday");

        Assert.Equal("friday night dinner", read.Title);
        Assert.Null(read.Due);
        Assert.Null(read.Repeat);
    }

    [Fact]
    public void Read_WithTheEndWordsDismissed_IsAPlainTitle()
    {
        var read = CapturePhrase.Read(
            "Plan for Monday",
            Today,
            "end:Monday");

        Assert.Equal("Plan for Monday", read.Title);
        Assert.Null(read.Due);
        Assert.Null(read.Repeat);
    }

    // With words at the end dismissed, the start is not read
    // either: it would stay in the title even if they were read.
    [Theory]
    [InlineData("tomorrow Plan for monday", "end:monday")]
    [InlineData("tomorrow call mom next friday", "end:next friday")]
    public void Read_WithTheEndDismissed_LeavesTheStartInTheTitle(
        string text,
        string dismissed)
    {
        var read = CapturePhrase.Read(text, Today, dismissed);

        Assert.Equal(text, read.Title);
        Assert.Null(read.Due);
        Assert.Null(read.Repeat);
    }

    // Words dismissed at the start were left in the title, and words
    // typed at the end are read.
    [Fact]
    public void Read_WithTheStartDismissed_ReadsTheEnd()
    {
        var read = CapturePhrase.Read(
            "friday dinner tomorrow",
            Today,
            "friday");

        Assert.Equal("friday dinner", read.Title);
        Assert.Equal(new DateOnly(2026, 11, 24), read.Due!.Date);
        Assert.Null(read.Repeat);
    }

    // Typed over: the dismissal is for words no longer there.
    [Fact]
    public void Read_WithOtherWordsDismissed_ReadsTheDate()
    {
        var read = CapturePhrase.Read(
            "tomorrow call the bank",
            Today,
            "friday");

        Assert.Equal("call the bank", read.Title);
        Assert.Equal(new DateOnly(2026, 11, 24), read.Due!.Date);
    }

    [Theory]
    [InlineData(
        "monday meeting notes",
        "Added 'meeting notes' to the inbox, due Mon 23 Nov")]
    [InlineData(
        "every friday eat a snack",
        "Added 'eat a snack' to the inbox, due Fri 27 Nov,"
            + " every week on Friday")]
    [InlineData("plain thought", "Added 'plain thought' to the inbox")]
    public async Task Capture_SaysWhatWasReadAndWhereItWent(
        string text,
        string description)
    {
        var page = await UiPage.OpenAsync(_host, "/next");

        await page.SubmitAsync("quick-capture", ("title", text));

        Assert.Equal(description, _host.LastChange()!.Value.Description);
    }

    // The header's quick-add is a posted form; the inbox's capture
    // updates in place, and is tried in the browser tests.
    [Theory]
    [InlineData("/next")]
    [InlineData("/waiting")]
    public async Task Capture_WithTheDateDismissed_IsAPlainTitle(string path)
    {
        var page = await UiPage.OpenAsync(_host, path);

        await page.SubmitAsync(
            "quick-capture",
            ("title", "friday night dinner"),
            (CapturePhrase.PlainField, "friday"));

        var inbox = await UiPage.OpenAsync(_host, "/inbox");
        Assert.Equal(["friday night dinner"], inbox.Texts("li.item > a"));
        Assert.Empty(inbox.Texts("li.item .fact"));
        Assert.Equal(
            "Added 'friday night dinner' to the inbox",
            _host.LastChange()!.Value.Description);
    }

    // A refused capture comes back with its text, and with its words
    // still dismissed, so that sending it again keeps them as text.
    [Fact]
    public async Task RefusedCapture_KeepsTheDismissal()
    {
        var page = await UiPage.OpenAsync(_host, "/next");
        var fields = page.Fields("quick-capture");
        await page.SendAsync(
            fields,
            ("title", "friday night dinner"),
            (CapturePhrase.PlainField, "friday"));

        // The same key with other values is refused on the page.
        var reply = await page.SendAsync(
            fields,
            ("title", "friday lunch"),
            (CapturePhrase.PlainField, "friday"));

        var shown = await UiPage.FromAsync(_host, "/next", reply);
        var field = shown.Document.QuerySelector(
            ".quick-add input[name=title]")!;
        Assert.Equal("friday lunch", field.GetAttribute("value"));
        Assert.Equal(
            "friday",
            field.GetAttribute("data-capture-dismissed"));
        Assert.Equal(
            "friday",
            shown.Document.QuerySelector(
                    $".quick-add input[name={CapturePhrase.PlainField}]")!
                .GetAttribute("value"));
        Assert.NotEmpty(shown.Texts("header [role=alert]"));

        var resent = shown.Fields("quick-capture");
        await shown.SendAsync(resent, ("title", "friday lunch"));

        var inbox = await UiPage.OpenAsync(_host, "/inbox");
        Assert.Contains("friday lunch", inbox.Texts("li.item > a"));
        Assert.Empty(inbox.Texts("li.item .fact"));
    }

    [Theory]
    [InlineData("/next", "every friday eat a snack")]
    [InlineData("/waiting", "every friday eat a snack")]
    [InlineData("/next", "eat a snack every friday")]
    public async Task Capture_SetsTheDueDateAndRepeat(
        string path,
        string typed)
    {
        var page = await UiPage.OpenAsync(_host, path);

        await page.SubmitAsync(
            "quick-capture",
            ("title", typed));

        var inbox = await UiPage.OpenAsync(_host, "/inbox");
        Assert.Equal(["eat a snack"], inbox.Texts("li.item > a"));
        var facts = inbox.Texts("li.item .fact");
        Assert.Contains(
            facts,
            fact => fact.StartsWith("due ", StringComparison.Ordinal));
        Assert.Contains(
            facts,
            fact => fact.StartsWith(
                "Every week on Friday",
                StringComparison.Ordinal));
        Assert.StartsWith(
            "Added 'eat a snack' to the inbox, due ",
            _host.LastChange()!.Value.Description,
            StringComparison.Ordinal);
    }
}
