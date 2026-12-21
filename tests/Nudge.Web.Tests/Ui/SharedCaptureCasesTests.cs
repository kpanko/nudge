using System.Text.Json;
using Nudge.Core;
using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// Runs testdata/capture-cases.json, the quick-add cases the server
/// and the Android app's quick add must both read alike.
/// </summary>
public sealed class SharedCaptureCasesTests
{
    private static readonly Lazy<JsonElement> Cases = new(Load);

    public static TheoryData<int> All()
    {
        var data = new TheoryData<int>();
        var count = Cases.Value.GetProperty("cases").GetArrayLength();
        for (var i = 0; i < count; i++)
        {
            data.Add(i);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Case_IsReadAsExpected(int index)
    {
        var root = Cases.Value;
        var c = root.GetProperty("cases")[index];
        var today = DateOnly.Parse(root.GetProperty("today").GetString()!);
        var names = new CaptureNames(
            Named(root.GetProperty("projects")),
            Named(root.GetProperty("contexts")));
        var text = c.GetProperty("text").GetString()!;

        var read = CapturePhrase.Read(
            CapturePhrase.Trim(text),
            today,
            Text(c, "dismissed"),
            names);

        var at = $"case {index} ({JsonSerializer.Serialize(text)})";
        Assert.True(
            Text(c, "title") == read.Title,
            $"{at}: title {read.Title}");
        Assert.True(
            Day(c, "due") == read.Due?.Date,
            $"{at}: due {read.Due?.Date}");
        Assert.True(
            Text(c, "repeat") == read.Repeat?.Rule,
            $"{at}: repeat {read.Repeat?.Rule}");
        Assert.True(
            Day(c, "repeatStart") == read.Repeat?.Start,
            $"{at}: repeat start {read.Repeat?.Start}");
        Assert.True(
            Text(c, "project") == read.Project?.Name,
            $"{at}: project {read.Project?.Name}");
        var contexts = c.TryGetProperty("contexts", out var list)
            ? list.EnumerateArray().Select(e => e.GetString()!).ToList()
            : [];
        Assert.True(
            contexts.SequenceEqual(read.Contexts.Select(n => n.Name)),
            $"{at}: contexts {string.Join(",", read.Contexts)}");
        Assert.True(
            Priority(Text(c, "priority")) == read.Priority,
            $"{at}: priority {read.Priority}");
        Assert.True(
            Day(c, "deadline") == read.Deadline,
            $"{at}: deadline {read.Deadline}");
    }

    private static List<CaptureName> Named(JsonElement names)
    {
        return names.EnumerateArray()
            .Select(e => new CaptureName(Guid.NewGuid(), e.GetString()!))
            .ToList();
    }

    private static string? Text(
        JsonElement c,
        string name)
    {
        return c.TryGetProperty(name, out var value)
            ? value.GetString()
            : null;
    }

    private static DateOnly? Day(
        JsonElement c,
        string name)
    {
        return Text(c, name) is { } text ? DateOnly.Parse(text) : null;
    }

    private static Priority? Priority(string? text)
    {
        return text switch
        {
            null => null,
            "p1" => Core.Priority.High,
            "p2" => Core.Priority.Medium,
            "p3" => Core.Priority.Low,
            _ => Core.Priority.None,
        };
    }

    private static JsonElement Load()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "testdata",
            "capture-cases.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }
}
