using Nudge.Web.Import;

namespace Nudge.Web.Tests.Import;

/// <summary>A Todoist account made of invented data.</summary>
internal sealed class FakeTodoist(string json) : ITodoistSource
{
    public TodoistSnapshot Snapshot { get; set; } = TodoistSnapshot.Parse(json);

    /// <summary>What a lookup of a gone task answers; Unknown if
    /// not listed.</summary>
    public Dictionary<string, TodoistFate> Fates { get; } = [];

    public List<string> LookedUp { get; } = [];

    public Task<TodoistSnapshot> SnapshotAsync(
        CancellationToken cancellationToken)
    {
        return Task.FromResult(Snapshot);
    }

    public Task<IReadOnlyDictionary<string, TodoistFate>> FatesAsync(
        IReadOnlyCollection<string> taskIds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        LookedUp.AddRange(taskIds);
        IReadOnlyDictionary<string, TodoistFate> found = taskIds
            .Where(Fates.ContainsKey)
            .ToDictionary(id => id, id => Fates[id]);
        return Task.FromResult(found);
    }

    /// <summary>The activity log's completion events; null stands
    /// for a log that could not be read.</summary>
    public List<TodoistActivity>? Events { get; set; } = [];

    /// <summary>The ranges the log was asked for.</summary>
    public List<(DateTimeOffset Since, DateTimeOffset Until)> EventsAsked
    {
        get;
    } = [];

    public Task<IReadOnlyList<TodoistActivity>?> CompletionEventsAsync(
        DateTimeOffset since,
        DateTimeOffset until,
        CancellationToken cancellationToken)
    {
        EventsAsked.Add((since, until));
        return Task.FromResult<IReadOnlyList<TodoistActivity>?>(
            Events?.ToList());
    }

    /// <summary>
    /// An invented account: an inbox, projects three deep, an
    /// archived project, a section, two labels (one in a different
    /// case from a context Nudge already has), and tasks with every
    /// kind of due date, a repeat rule Nudge reads and one it does
    /// not, reminders of each type, a subtask, a description, a
    /// deadline, a duration and comments.
    /// </summary>
    public const string Account =
        """
        {
          "sync_token": "abc",
          "full_sync": true,
          "user": { "id": "9", "inbox_project_id": "100",
                    "date_format": 1, "tz_info": {} },
          "projects": [
            { "id": "100", "name": "Inbox", "parent_id": null,
              "child_order": 0, "is_archived": false,
              "is_deleted": false, "inbox_project": true },
            { "id": "200", "name": "Home", "parent_id": null,
              "child_order": 1, "is_archived": false,
              "is_deleted": false },
            { "id": "202", "name": "Beds", "parent_id": "201",
              "child_order": 1, "is_archived": false,
              "is_deleted": false },
            { "id": "201", "name": "Garden", "parent_id": "200",
              "child_order": 2, "is_archived": false,
              "is_deleted": false },
            { "id": "300", "name": "Old stuff", "parent_id": null,
              "child_order": 3, "is_archived": true,
              "is_deleted": false },
            { "id": "400", "name": "Waiting room", "parent_id": null,
              "child_order": 4, "is_archived": false,
              "is_deleted": false }
          ],
          "sections": [
            { "id": "500", "name": "Spring", "project_id": "200",
              "is_archived": false, "is_deleted": false }
          ],
          "labels": [
            { "id": "600", "name": "Phone", "is_deleted": false },
            { "id": "601", "name": "errands", "is_deleted": false }
          ],
          "items": [
            { "id": "1000", "content": "Buy stamps", "description": "",
              "project_id": "100", "section_id": null,
              "parent_id": null, "labels": ["phone"], "priority": 4,
              "due": { "date": "2031-03-04", "timezone": null,
                       "string": "Mar 4", "lang": "en",
                       "is_recurring": false },
              "deadline": null, "duration": null, "checked": false,
              "is_deleted": false, "completed_at": null },
            { "id": "1001", "content": "Water plants",
              "description": "", "project_id": "202",
              "section_id": null, "parent_id": null, "labels": [],
              "priority": 3,
              "due": { "date": "2031-03-05T07:30:00",
                       "timezone": null,
                       "string": "every other day at 7:30",
                       "lang": "en", "is_recurring": true },
              "deadline": null, "duration": null, "checked": false,
              "is_deleted": false, "completed_at": null },
            { "id": "1002", "content": "Call plumber",
              "description": "", "project_id": "200",
              "section_id": "500", "parent_id": null,
              "labels": ["errands"], "priority": 2,
              "due": { "date": "2031-03-06T15:00:00Z",
                       "timezone": "America/Chicago",
                       "string": "Mar 6 9am", "lang": "en",
                       "is_recurring": false },
              "deadline": null, "duration": null, "checked": false,
              "is_deleted": false, "completed_at": null },
            { "id": "1003", "content": "Odd repeat",
              "description": "", "project_id": "200",
              "section_id": null, "parent_id": null, "labels": [],
              "priority": 1,
              "due": { "date": "2031-03-07", "timezone": null,
                       "string": "every 3rd workday", "lang": "en",
                       "is_recurring": true },
              "deadline": null, "duration": null, "checked": false,
              "is_deleted": false, "completed_at": null },
            { "id": "1004", "content": "Seed list",
              "description": "Tomatoes first", "project_id": "201",
              "section_id": null, "parent_id": "1001", "labels": [],
              "priority": 1, "due": null,
              "deadline": { "date": "2031-04-01", "lang": "en" },
              "duration": { "amount": 30, "unit": "minute" },
              "checked": false, "is_deleted": false,
              "completed_at": null },
            { "id": "1005", "content": "Archived task",
              "description": "", "project_id": "300",
              "section_id": null, "parent_id": null, "labels": [],
              "priority": 1, "due": null, "deadline": null,
              "duration": null, "checked": false, "is_deleted": false,
              "completed_at": null },
            { "id": "1006", "content": "Reply from Sam",
              "description": "", "project_id": "400",
              "section_id": null, "parent_id": null, "labels": [],
              "priority": 1, "due": null, "deadline": null,
              "duration": null, "checked": false, "is_deleted": false,
              "completed_at": null },
            { "id": "1007", "content": "Done already",
              "description": "", "project_id": "200",
              "section_id": null, "parent_id": null, "labels": [],
              "priority": 1, "due": null, "deadline": null,
              "duration": null, "checked": true, "is_deleted": false,
              "completed_at": "2031-03-01T10:00:00Z" }
          ],
          "reminders": [
            { "id": "700", "item_id": "1001", "type": "relative",
              "due": null, "minute_offset": 30, "is_deleted": false },
            { "id": "701", "item_id": "1002", "type": "absolute",
              "due": { "date": "2031-03-06T14:00:00Z",
                       "timezone": "America/Chicago",
                       "string": null, "lang": "en",
                       "is_recurring": false },
              "minute_offset": null, "is_deleted": false },
            { "id": "702", "item_id": "1002", "type": "location",
              "due": null, "minute_offset": null, "is_deleted": false }
          ],
          "notes": [
            { "id": "801", "item_id": "1004", "content": "",
              "posted_at": "2031-02-02T10:00:00.000000Z",
              "file_attachment": { "file_name": "plan.pdf",
                "file_url": "https://example.com/plan.pdf" },
              "is_deleted": false },
            { "id": "800", "item_id": "1004",
              "content": "Use the blue pots",
              "posted_at": "2031-02-01T10:00:00.000000Z",
              "file_attachment": null, "is_deleted": false }
          ]
        }
        """;
}
