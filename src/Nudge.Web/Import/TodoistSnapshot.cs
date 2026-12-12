using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nudge.Web.Import;

/// <summary>
/// The owner's live Todoist data, as one full sync of the Todoist
/// API v1 returns it (<c>POST /api/v1/sync</c> with sync token
/// <c>*</c>). Only the fields the import uses are read; anything
/// else is ignored.
/// </summary>
public sealed record TodoistSnapshot
{
    [JsonPropertyName("user")]
    public TodoistUser? User { get; init; }

    [JsonPropertyName("projects")]
    public List<TodoistProject> Projects { get; init; } = [];

    [JsonPropertyName("sections")]
    public List<TodoistSection> Sections { get; init; } = [];

    [JsonPropertyName("items")]
    public List<TodoistTask> Items { get; init; } = [];

    [JsonPropertyName("labels")]
    public List<TodoistLabel> Labels { get; init; } = [];

    [JsonPropertyName("reminders")]
    public List<TodoistReminder> Reminders { get; init; } = [];

    [JsonPropertyName("notes")]
    public List<TodoistComment> Notes { get; init; } = [];

    /// <exception cref="JsonException">The text is not a sync
    /// response.</exception>
    public static TodoistSnapshot Parse(string json)
    {
        return JsonSerializer.Deserialize<TodoistSnapshot>(json)
            ?? throw new JsonException("The sync response is empty.");
    }
}

public sealed record TodoistUser
{
    [JsonPropertyName("inbox_project_id")]
    public string? InboxProjectId { get; init; }

    /// <summary>0 for day first (DD-MM-YYYY), 1 for month first
    /// (MM-DD-YYYY).</summary>
    [JsonPropertyName("date_format")]
    public int DateFormat { get; init; }
}

public sealed record TodoistProject
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    [JsonPropertyName("name")]
    public string Name { get; init; } = "";

    [JsonPropertyName("parent_id")]
    public string? ParentId { get; init; }

    [JsonPropertyName("child_order")]
    public int ChildOrder { get; init; }

    [JsonPropertyName("is_archived")]
    public bool IsArchived { get; init; }

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; init; }

    /// <summary>Sent, as true, only for the inbox.</summary>
    [JsonPropertyName("inbox_project")]
    public bool InboxProject { get; init; }
}

public sealed record TodoistSection
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    [JsonPropertyName("name")]
    public string Name { get; init; } = "";

    [JsonPropertyName("project_id")]
    public string ProjectId { get; init; } = "";

    [JsonPropertyName("is_archived")]
    public bool IsArchived { get; init; }

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; init; }
}

public sealed record TodoistTask
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    [JsonPropertyName("content")]
    public string Content { get; init; } = "";

    [JsonPropertyName("description")]
    public string Description { get; init; } = "";

    [JsonPropertyName("project_id")]
    public string ProjectId { get; init; } = "";

    [JsonPropertyName("section_id")]
    public string? SectionId { get; init; }

    [JsonPropertyName("parent_id")]
    public string? ParentId { get; init; }

    /// <summary>Label names, not ids.</summary>
    [JsonPropertyName("labels")]
    public List<string> Labels { get; init; } = [];

    /// <summary>4 is Todoist's p1 (urgent), 1 its p4 (none).
    /// </summary>
    [JsonPropertyName("priority")]
    public int Priority { get; init; } = 1;

    [JsonPropertyName("due")]
    public TodoistDue? Due { get; init; }

    [JsonPropertyName("deadline")]
    public TodoistDeadline? Deadline { get; init; }

    [JsonPropertyName("duration")]
    public TodoistDuration? Duration { get; init; }

    [JsonPropertyName("checked")]
    public bool Checked { get; init; }

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; init; }

    [JsonPropertyName("completed_at")]
    public string? CompletedAt { get; init; }

    [JsonPropertyName("child_order")]
    public int ChildOrder { get; init; }
}

public sealed record TodoistDue
{
    /// <summary><c>2026-12-10</c> (a day), <c>2026-12-10T09:00:00</c>
    /// (a floating time) or <c>2026-12-10T14:00:00Z</c> (a fixed
    /// instant, with <see cref="Timezone"/> set).</summary>
    [JsonPropertyName("date")]
    public string Date { get; init; } = "";

    [JsonPropertyName("timezone")]
    public string? Timezone { get; init; }

    [JsonPropertyName("string")]
    public string? String { get; init; }

    [JsonPropertyName("lang")]
    public string? Lang { get; init; }

    [JsonPropertyName("is_recurring")]
    public bool IsRecurring { get; init; }
}

public sealed record TodoistDeadline
{
    [JsonPropertyName("date")]
    public string Date { get; init; } = "";
}

public sealed record TodoistDuration
{
    [JsonPropertyName("amount")]
    public int Amount { get; init; }

    [JsonPropertyName("unit")]
    public string Unit { get; init; } = "";
}

public sealed record TodoistLabel
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    [JsonPropertyName("name")]
    public string Name { get; init; } = "";

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; init; }
}

public sealed record TodoistReminder
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    [JsonPropertyName("item_id")]
    public string ItemId { get; init; } = "";

    /// <summary><c>relative</c>, <c>absolute</c> or
    /// <c>location</c>.</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = "";

    [JsonPropertyName("due")]
    public TodoistDue? Due { get; init; }

    [JsonPropertyName("minute_offset")]
    public int? MinuteOffset { get; init; }

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; init; }
}

public sealed record TodoistComment
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    [JsonPropertyName("item_id")]
    public string ItemId { get; init; } = "";

    [JsonPropertyName("content")]
    public string Content { get; init; } = "";

    [JsonPropertyName("posted_at")]
    public string? PostedAt { get; init; }

    [JsonPropertyName("file_attachment")]
    public TodoistAttachment? FileAttachment { get; init; }

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; init; }
}

public sealed record TodoistAttachment
{
    [JsonPropertyName("file_name")]
    public string FileName { get; init; } = "";

    [JsonPropertyName("file_url")]
    public string? FileUrl { get; init; }
}

/// <summary>What became of a task that is no longer in the sync
/// response.</summary>
public enum TodoistTaskFate
{
    /// <summary>Todoist does not say, or the request failed.
    /// </summary>
    Unknown,

    Completed,

    /// <summary>Neither open nor completed in the past year.
    /// </summary>
    Deleted,

    /// <summary>Still open in Todoist (in an archived project, for
    /// example).</summary>
    Open,
}

/// <summary>A task's fate, with when it was completed if it was.
/// </summary>
public sealed record TodoistFate(
    TodoistTaskFate Fate,
    DateTimeOffset? CompletedAt = null);

/// <summary>Where the import reads Todoist from: the live API, or
/// invented data in tests.</summary>
public interface ITodoistSource
{
    Task<TodoistSnapshot> SnapshotAsync(CancellationToken cancellationToken);

    /// <summary>
    /// What became of tasks no longer among the open ones. Never
    /// throws for a failed request: a task Todoist could not be
    /// asked about is <see cref="TodoistTaskFate.Unknown"/>.
    /// </summary>
    Task<IReadOnlyDictionary<string, TodoistFate>> FatesAsync(
        IReadOnlyCollection<string> taskIds,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// The activity log's task completions, and the events that took
    /// one back, from <paramref name="since"/> up to
    /// <paramref name="until"/>; null if they could not all be read.
    /// Never throws for a failed request.
    /// </summary>
    Task<IReadOnlyList<TodoistActivity>?> CompletionEventsAsync(
        DateTimeOffset since,
        DateTimeOffset until,
        CancellationToken cancellationToken);
}
