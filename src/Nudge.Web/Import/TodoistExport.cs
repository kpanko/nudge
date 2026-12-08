using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nudge.Web.Import;

/// <summary>
/// The parts of a Todoist export (the zip Todoist emails on request)
/// that the history import reads: the activity log
/// (<c>activities_0000.json</c> and on) and the tasks
/// (<c>items_0000.json</c> and on), each a JSON array. Only the
/// fields the import uses are read; anything else is ignored.
/// </summary>
public sealed record TodoistExport
{
    public List<TodoistActivity> Activities { get; init; } = [];

    public List<TodoistExportItem> Items { get; init; } = [];

    /// <summary>Reads the export from its zip.</summary>
    /// <exception cref="InvalidDataException">The file is not a zip,
    /// or holds no activity log.</exception>
    /// <exception cref="JsonException">A file in it is not the JSON
    /// expected.</exception>
    public static TodoistExport Read(Stream zip)
    {
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        var activities = new List<TodoistActivity>();
        var items = new List<TodoistExportItem>();
        var logFound = false;
        foreach (var entry in archive.Entries
                     .OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            var name = entry.Name;
            if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (name.StartsWith("activities_", StringComparison.Ordinal))
            {
                activities.AddRange(ReadList<TodoistActivity>(entry));
                logFound = true;
            }
            else if (name.StartsWith("items_", StringComparison.Ordinal))
            {
                items.AddRange(ReadList<TodoistExportItem>(entry));
            }
        }

        if (!logFound)
        {
            throw new InvalidDataException(
                "The zip holds no activity log (activities_*.json): is"
                + " it a Todoist export?");
        }

        return new TodoistExport { Activities = activities, Items = items };
    }

    private static List<T> ReadList<T>(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return JsonSerializer.Deserialize<List<T>>(stream)
            ?? throw new JsonException($"{entry.FullName} is empty.");
    }
}

/// <summary>One event of the export's activity log.</summary>
public sealed record TodoistActivity
{
    /// <summary>The event's id: a number too large for any integer
    /// type, so kept as the JSON holds it.</summary>
    [JsonPropertyName("id")]
    public JsonElement Id { get; init; }

    /// <summary>A key that puts events in the order of their ids.
    /// </summary>
    public (int Length, string Digits) Order
    {
        get
        {
            var text = Id.ValueKind switch
            {
                JsonValueKind.String => Id.GetString() ?? "",
                JsonValueKind.Number => Id.GetRawText(),
                _ => "",
            };
            return (text.Length, text);
        }
    }

    /// <summary><c>item</c>, <c>note</c> or <c>project</c>.</summary>
    [JsonPropertyName("object_type")]
    public string ObjectType { get; init; } = "";

    /// <summary>Such as <c>completed</c> or <c>uncompleted</c>.
    /// </summary>
    [JsonPropertyName("event_type")]
    public string EventType { get; init; } = "";

    /// <summary>The task's id. Old events may carry one number for
    /// many tasks, an id Todoist could not carry over to its new
    /// ids.</summary>
    [JsonPropertyName("object_id")]
    public string? ObjectId { get; init; }

    /// <summary>When it happened, in UTC.</summary>
    [JsonPropertyName("event_date")]
    public string EventDate { get; init; } = "";

    [JsonPropertyName("parent_project_id")]
    public string? ParentProjectId { get; init; }

    /// <summary>Details, which vary with the event and its age.
    /// </summary>
    [JsonPropertyName("extra_data")]
    public JsonElement ExtraData { get; init; }

    /// <summary>The task's title then.</summary>
    public string? Content => Text("content");

    /// <summary>Whether the task repeated; absent from most old
    /// events.</summary>
    public bool IsRecurring =>
        ExtraData.ValueKind == JsonValueKind.Object
        && ExtraData.TryGetProperty("is_recurring", out var value)
        && value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.Number => value.TryGetInt32(out var n) && n != 0,
            _ => false,
        };

    /// <summary>The due date of the occurrence completed, as a
    /// wall-clock time (<c>2026-11-02T00:00:00</c>); only on recent
    /// events.</summary>
    public string? CompletedDueDateLocal => Text("completed_due_date_local");

    /// <summary>The task's due date, as an instant in UTC; on some
    /// older events.</summary>
    public string? DueDate => Text("due_date");

    private string? Text(string name) =>
        ExtraData.ValueKind == JsonValueKind.Object
        && ExtraData.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

/// <summary>One task of the export, open or completed.</summary>
public sealed record TodoistExportItem
{
    /// <summary>Null if the export has none, despite the type.
    /// </summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    [JsonPropertyName("content")]
    public string Content { get; init; } = "";

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("project_id")]
    public string? ProjectId { get; init; }

    [JsonPropertyName("section_id")]
    public string? SectionId { get; init; }

    [JsonPropertyName("is_completed")]
    public bool IsCompleted { get; init; }

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; init; }

    /// <summary>When it was last completed, in UTC; missing on some
    /// completed tasks.</summary>
    [JsonPropertyName("date_completed")]
    public string? DateCompleted { get; init; }

    [JsonPropertyName("due")]
    public TodoistExportDue? Due { get; init; }
}

public sealed record TodoistExportDue
{
    /// <summary><c>2026-11-02</c>, or with a time.</summary>
    [JsonPropertyName("date")]
    public string? Date { get; init; }

    [JsonPropertyName("is_recurring")]
    public bool IsRecurring { get; init; }
}
