using System.Globalization;
using System.Net;
using System.Net.Http.Headers;

namespace Nudge.Web.Import;

/// <summary>
/// Reads the owner's Todoist account through the Todoist API v1 with
/// a personal API token. It only reads: nothing is ever sent to
/// Todoist that would change it. The token is held in the request
/// headers and is never written anywhere.
/// </summary>
public sealed class TodoistClient : ITodoistSource
{
    public static readonly Uri DefaultBase = new("https://api.todoist.com/");

    private const string Resources =
        "[\"user\",\"projects\",\"sections\",\"items\",\"labels\","
        + "\"reminders\",\"notes\"]";

    private readonly HttpClient _http;

    /// <param name="http">Used as it is, with its own handler; in
    /// tests, a handler that serves invented responses.</param>
    /// <param name="token">The owner's personal API token.</param>
    public TodoistClient(
        HttpClient http,
        string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        _http = http;
        _http.BaseAddress ??= DefaultBase;
        _http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    /// <exception cref="TodoistException">Todoist refused the
    /// request or answered with something that is not a sync
    /// response.</exception>
    public async Task<TodoistSnapshot> SnapshotAsync(
        CancellationToken cancellationToken)
    {
        using var body = new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["sync_token"] = "*",
                ["resource_types"] = Resources,
            });
        using var response = await _http.PostAsync(
            "api/v1/sync",
            body,
            cancellationToken);
        var text = await response.Content.ReadAsStringAsync(
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new TodoistException(Refusal(response.StatusCode));
        }

        try
        {
            return TodoistSnapshot.Parse(text);
        }
        catch (System.Text.Json.JsonException e)
        {
            throw new TodoistException(
                "Todoist's answer was not a sync response: " + e.Message);
        }
    }

    /// <summary>
    /// Completions are looked for in the past year, in the windows of
    /// at most three months that Todoist allows; a task not completed
    /// in that time is then asked for on its own, which Todoist
    /// answers only for an open task. One that is neither is taken to
    /// be deleted.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, TodoistFate>> FatesAsync(
        IReadOnlyCollection<string> taskIds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var fates = new Dictionary<string, TodoistFate>();
        if (taskIds.Count == 0)
        {
            return fates;
        }

        var wanted = taskIds.ToHashSet();
        var until = now.AddDays(1);
        var horizon = now.AddDays(-HorizonDays);
        while (until > horizon)
        {
            var since = until.AddDays(-WindowDays) < horizon
                ? horizon
                : until.AddDays(-WindowDays);
            if (!await CompletedAsync(
                    since,
                    until,
                    wanted,
                    fates,
                    cancellationToken))
            {
                // Without the whole year, "not completed" cannot be
                // told from "deleted".
                return taskIds.ToDictionary(
                    id => id,
                    id => fates.GetValueOrDefault(id)
                        ?? new TodoistFate(TodoistTaskFate.Unknown));
            }

            until = since;
        }

        foreach (var id in wanted.Where(id => !fates.ContainsKey(id)))
        {
            fates[id] = await ActiveAsync(id, cancellationToken);
        }

        return fates;
    }

    /// <summary>A whole year back, leap years included.</summary>
    private const int HorizonDays = 366;

    /// <summary>The most Todoist allows in one request.</summary>
    private const int WindowDays = 90;

    /// <summary>Adds the wanted tasks completed in one window;
    /// false if Todoist could not be asked.</summary>
    private async Task<bool> CompletedAsync(
        DateTimeOffset since,
        DateTimeOffset until,
        HashSet<string> wanted,
        Dictionary<string, TodoistFate> fates,
        CancellationToken cancellationToken)
    {
        string? cursor = null;
        do
        {
            var query =
                "api/v1/tasks/completed/by_completion_date?limit=200"
                + "&since=" + Uri.EscapeDataString(Stamp(since))
                + "&until=" + Uri.EscapeDataString(Stamp(until))
                + (cursor is null
                    ? ""
                    : "&cursor=" + Uri.EscapeDataString(cursor));
            CompletedPage? page;
            try
            {
                using var response = await _http.GetAsync(
                    query,
                    cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return false;
                }

                page = System.Text.Json.JsonSerializer
                    .Deserialize<CompletedPage>(
                        await response.Content.ReadAsStringAsync(
                            cancellationToken));
            }
            catch (Exception e) when (
                e is HttpRequestException or TaskCanceledException
                    or System.Text.Json.JsonException)
            {
                return false;
            }

            if (page is null)
            {
                return false;
            }

            foreach (var task in page.Items)
            {
                if (wanted.Contains(task.Id) && !fates.ContainsKey(task.Id))
                {
                    fates[task.Id] = new TodoistFate(
                        TodoistTaskFate.Completed,
                        Parse(task.CompletedAt));
                }
            }

            cursor = string.IsNullOrEmpty(page.NextCursor)
                ? null
                : page.NextCursor;
        }
        while (cursor is not null);

        return true;
    }

    private async Task<TodoistFate> ActiveAsync(
        string taskId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(
                "api/v1/tasks/" + Uri.EscapeDataString(taskId),
                cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new TodoistFate(TodoistTaskFate.Deleted);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new TodoistFate(TodoistTaskFate.Unknown);
            }

            var task = System.Text.Json.JsonSerializer
                .Deserialize<TodoistTask>(
                    await response.Content.ReadAsStringAsync(
                        cancellationToken));
            return task switch
            {
                null => new TodoistFate(TodoistTaskFate.Unknown),
                { IsDeleted: true } => new TodoistFate(TodoistTaskFate.Deleted),
                { Checked: true } => new TodoistFate(
                    TodoistTaskFate.Completed,
                    Parse(task.CompletedAt)),
                _ => new TodoistFate(TodoistTaskFate.Open),
            };
        }
        catch (Exception e) when (
            e is HttpRequestException or TaskCanceledException
                or System.Text.Json.JsonException)
        {
            return new TodoistFate(TodoistTaskFate.Unknown);
        }
    }

    /// <summary>
    /// Reads the activity log (<c>GET /api/v1/activities</c>), both
    /// kinds of event at once, a week at a time and page by page.
    /// Todoist says a date range changes how it pages, without saying
    /// how, so a full page with no next page is not taken as the end:
    /// that window is read again in halves. Only events in the range
    /// are kept, whatever order Todoist gives them in.
    /// </summary>
    public async Task<IReadOnlyList<TodoistActivity>?> CompletionEventsAsync(
        DateTimeOffset since,
        DateTimeOffset until,
        CancellationToken cancellationToken)
    {
        // Todoist is sent whole seconds; so the range is cut there too,
        // or an event at the edge of a window could fall between two.
        since = Whole(since);
        until = Whole(until) < until ? Whole(until).AddSeconds(1) : until;
        var events = new List<TodoistActivity>();
        for (var from = since; from < until; from = from.AddDays(7))
        {
            var to = from.AddDays(7) < until ? from.AddDays(7) : until;
            var found = await EventsAsync(from, to, cancellationToken);
            if (found is null)
            {
                return null;
            }

            events.AddRange(found);
        }

        return events;
    }

    /// <summary>The most events Todoist gives in one page.</summary>
    private const int EventPage = 200;

    /// <summary>A window no smaller than this is not split.</summary>
    private static readonly TimeSpan SmallestWindow = TimeSpan.FromHours(1);

    /// <summary>The completion events of one window; null if they
    /// could not all be read.</summary>
    private async Task<List<TodoistActivity>?> EventsAsync(
        DateTimeOffset since,
        DateTimeOffset until,
        CancellationToken cancellationToken)
    {
        var events = new List<TodoistActivity>();
        var cursors = new HashSet<string>();
        string? cursor = null;
        do
        {
            var query =
                $"api/v1/activities?limit={EventPage}"
                + "&object_event_types="
                + Uri.EscapeDataString(CompletionEvents)
                + "&date_from=" + Uri.EscapeDataString(Stamp(since))
                + "&date_to=" + Uri.EscapeDataString(Stamp(until))
                + (cursor is null
                    ? ""
                    : "&cursor=" + Uri.EscapeDataString(cursor));
            ActivityPage? page;
            try
            {
                using var response = await _http.GetAsync(
                    query,
                    cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                page = System.Text.Json.JsonSerializer
                    .Deserialize<ActivityPage>(
                        await response.Content.ReadAsStringAsync(
                            cancellationToken));
            }
            catch (Exception e) when (
                e is HttpRequestException or TaskCanceledException
                    or System.Text.Json.JsonException)
            {
                return null;
            }

            if (page?.Results is not { } results)
            {
                return null;
            }

            events.AddRange(results.Where(a =>
                a.ObjectType == "item"
                && a.EventType is "completed" or "uncompleted"
                && Parse(a.EventDate) is { } at
                && at >= since
                && at < until));
            cursor = string.IsNullOrEmpty(page.NextCursor)
                ? null
                : page.NextCursor;
            if (cursor is null && results.Count >= EventPage)
            {
                // Perhaps cut short: read the window again in halves.
                if (until - since <= SmallestWindow)
                {
                    return null;
                }

                var middle = Whole(since + (until - since) / 2);
                var first = await EventsAsync(
                    since,
                    middle,
                    cancellationToken);
                var second = first is null
                    ? null
                    : await EventsAsync(middle, until, cancellationToken);
                return second is null ? null : [.. first!, .. second];
            }

            // A cursor seen before would go round for ever.
            if (cursor is not null && !cursors.Add(cursor))
            {
                return null;
            }
        }
        while (cursor is not null);

        return events;
    }

    /// <summary>The filter, as Todoist's example writes it: a JSON
    /// array of <c>type:event</c>.</summary>
    private const string CompletionEvents =
        "[\"item:completed\",\"item:uncompleted\"]";

    private static DateTimeOffset Whole(DateTimeOffset at) =>
        new(at.Ticks - (at.Ticks % TimeSpan.TicksPerSecond), at.Offset);

    private static string Stamp(DateTimeOffset at) =>
        at.UtcDateTime.ToString(
            "yyyy-MM-dd'T'HH:mm:ss'Z'",
            CultureInfo.InvariantCulture);

    private static DateTimeOffset? Parse(string? text) =>
        DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var at)
            ? at
            : null;

    private sealed record CompletedPage
    {
        [System.Text.Json.Serialization.JsonPropertyName("items")]
        public List<TodoistTask> Items { get; init; } = [];

        [System.Text.Json.Serialization.JsonPropertyName("next_cursor")]
        public string? NextCursor { get; init; }
    }

    private sealed record ActivityPage
    {
        [System.Text.Json.Serialization.JsonPropertyName("results")]
        public List<TodoistActivity>? Results { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("next_cursor")]
        public string? NextCursor { get; init; }
    }

    private static string Refusal(HttpStatusCode status)
    {
        return status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                "Todoist did not accept the API token. Copy it again from"
                + " Todoist's Settings, Integrations, Developer.",
            HttpStatusCode.TooManyRequests =>
                "Todoist says there have been too many requests. Wait"
                + " fifteen minutes and try again.",
            _ => $"Todoist answered {(int)status} {status}.",
        };
    }
}

/// <summary>Todoist could not be read.</summary>
public sealed class TodoistException(string message) : Exception(message);
