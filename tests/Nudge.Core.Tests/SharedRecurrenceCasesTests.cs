using System.Globalization;
using System.Text.Json;

namespace Nudge.Core.Tests;

/// <summary>
/// Runs testdata/recurrence-cases.json, the recurrence cases the
/// Kotlin engine of the Android app must pass too.
/// </summary>
public class SharedRecurrenceCasesTests
{
    private static readonly Lazy<JsonElement> Cases = new(Load);

    public static TheoryData<int> ParseCases => Indexes("parse");

    public static TheoryData<int> RejectCases => Indexes("reject");

    public static TheoryData<int> NextCases => Indexes("next");

    public static TheoryData<int> CompletionCases => Indexes("completion");

    [Fact]
    public void EveryCaseNameIsUnique()
    {
        var names = new[] { "next", "completion" }
            .SelectMany(section => Section(section).EnumerateArray())
            .Select(c => c.GetProperty("name").GetString())
            .ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(ParseCases))]
    public void Parse(int index)
    {
        var c = Section("parse")[index];

        var rule = RecurrenceRule.Parse(Text(c, "rule"));

        Assert.Equal(Text(c, "canonical"), rule.ToString());
    }

    [Theory]
    [MemberData(nameof(RejectCases))]
    public void Reject(int index)
    {
        var text = Section("reject")[index].GetString()!;

        Assert.Throws<FormatException>(() => RecurrenceRule.Parse(text));
    }

    [Theory]
    [MemberData(nameof(NextCases))]
    public void Next(int index)
    {
        var c = Section("next")[index];
        var rule = RecurrenceRule.Parse(Text(c, "rule"));
        var anchor = Day(c, "anchor")!.Value;
        var date = Day(c, "date")!.Value;

        var actual = Text(c, "kind") switch
        {
            "after" => rule.NextAfter(anchor, date),
            "onOrAfter" => rule.NextOnOrAfter(anchor, date),
            var kind => throw new InvalidDataException(
                $"Unknown kind {kind}."),
        };

        Assert.True(
            Day(c, "expected") == actual,
            $"{Text(c, "name")}: expected {Day(c, "expected")},"
            + $" got {actual}.");
    }

    [Theory]
    [MemberData(nameof(CompletionCases))]
    public void Completion(int index)
    {
        var c = Section("completion")[index];
        var mode = Text(c, "mode") switch
        {
            "fixed" => RecurrenceMode.FixedSchedule,
            "afterCompletion" => RecurrenceMode.AfterCompletion,
            var other => throw new InvalidDataException(
                $"Unknown mode {other}."),
        };
        var recurrence = new Recurrence(
            RecurrenceRule.Parse(Text(c, "rule")),
            mode,
            Day(c, "anchor")!.Value);

        var actual = recurrence.NextAfterCompletion(
            Day(c, "occurrence")!.Value,
            Day(c, "completedOn")!.Value);

        Assert.True(
            Day(c, "expected") == actual,
            $"{Text(c, "name")}: expected {Day(c, "expected")},"
            + $" got {actual}.");
    }

    private static JsonElement Load()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "testdata",
            "recurrence-cases.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    private static JsonElement Section(string name)
    {
        return Cases.Value.GetProperty(name);
    }

    private static TheoryData<int> Indexes(string section)
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < Section(section).GetArrayLength(); i++)
        {
            data.Add(i);
        }

        return data;
    }

    private static string Text(
        JsonElement c,
        string property)
    {
        return c.GetProperty(property).GetString()!;
    }

    private static DateOnly? Day(
        JsonElement c,
        string property)
    {
        var value = c.GetProperty(property);
        return value.ValueKind == JsonValueKind.Null
            ? null
            : DateOnly.ParseExact(
                value.GetString()!,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture);
    }
}
