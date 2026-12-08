using System.Net;
using Nudge.Web.Import;

namespace Nudge.Web.Tests.Import;

/// <summary>The Todoist API client, against a handler that answers
/// with invented responses instead of Todoist.</summary>
public sealed class TodoistClientTests
{
    private sealed class Handler(
        Func<HttpRequestMessage, HttpResponseMessage> answer)
        : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Seen { get; }
            = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? ""
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Seen.Add((request, body));
            return answer(request);
        }
    }

    private static HttpResponseMessage Json(
        string json,
        HttpStatusCode status = HttpStatusCode.OK)
    {
        return new HttpResponseMessage(status)
        {
            Content = new StringContent(json),
        };
    }

    [Fact]
    public async Task Snapshot_IsOneFullSyncWithTheToken()
    {
        var handler = new Handler(_ => Json(FakeTodoist.Account));
        var client = new TodoistClient(new HttpClient(handler), " secret ");

        var snapshot = await client.SnapshotAsync(default);

        var (request, body) = Assert.Single(handler.Seen);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(
            "https://api.todoist.com/api/v1/sync",
            request.RequestUri?.ToString());
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal("secret", request.Headers.Authorization?.Parameter);
        var form = body.Split('&')
            .Select(Uri.UnescapeDataString)
            .ToList();
        Assert.Contains("sync_token=*", form);
        Assert.Contains(
            form,
            f => f.StartsWith("resource_types=[", StringComparison.Ordinal)
                && f.Contains("\"items\"", StringComparison.Ordinal));

        Assert.Equal("100", snapshot.User?.InboxProjectId);
        Assert.Equal(6, snapshot.Projects.Count);
        Assert.Equal(8, snapshot.Items.Count);
        Assert.Equal(["phone"], snapshot.Items[0].Labels);
        Assert.True(snapshot.Items[1].Due?.IsRecurring);
        Assert.Equal(30, snapshot.Reminders[0].MinuteOffset);
        Assert.Equal(
            "plan.pdf",
            snapshot.Notes[0].FileAttachment?.FileName);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "did not accept")]
    [InlineData(HttpStatusCode.TooManyRequests, "too many requests")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task Snapshot_SaysWhyTodoistRefused(
        HttpStatusCode status,
        string expected)
    {
        var client = new TodoistClient(
            new HttpClient(new Handler(_ => Json("{}", status))),
            "secret");

        var e = await Assert.ThrowsAsync<TodoistException>(
            () => client.SnapshotAsync(default));

        Assert.Contains(expected, e.Message);
        Assert.DoesNotContain("secret", e.Message);
    }

    [Fact]
    public async Task Snapshot_RefusesSomethingThatIsNotJson()
    {
        var client = new TodoistClient(
            new HttpClient(new Handler(_ => Json("<html>"))),
            "secret");

        await Assert.ThrowsAsync<TodoistException>(
            () => client.SnapshotAsync(default));
    }

    private static readonly DateTimeOffset Now =
        new(2031, 3, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Fates_FindsCompletionsThenAsksForTheRest()
    {
        var handler = new Handler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (uri.Contains("/tasks/completed/by_completion_date"))
            {
                // Two pages in the most recent window, none before.
                if (uri.Contains("cursor=next.page"))
                {
                    return Json(
                        """
                        {"items":[{"id":"2","checked":true,
                          "completed_at":"2031-02-20T08:00:00.000000Z"}],
                         "next_cursor":null}
                        """);
                }

                return uri.Contains("until=2031-03-02")
                    ? Json(
                        """
                        {"items":[{"id":"9","checked":true,
                          "completed_at":"2031-02-21T08:00:00Z"}],
                         "next_cursor":"next.page"}
                        """)
                    : Json("""{"items":[],"next_cursor":null}""");
            }

            return uri.EndsWith("/tasks/3", StringComparison.Ordinal)
                ? Json("""{"id":"3","checked":false,"is_deleted":false}""")
                : uri.EndsWith("/tasks/4", StringComparison.Ordinal)
                    ? Json("{}", HttpStatusCode.NotFound)
                    : Json("{}", HttpStatusCode.BadGateway);
        });
        var client = new TodoistClient(new HttpClient(handler), "secret");

        var fates = await client.FatesAsync(["2", "3", "4", "5"], Now, default);

        Assert.Equal(
            new TodoistFate(
                TodoistTaskFate.Completed,
                new DateTimeOffset(2031, 2, 20, 8, 0, 0, TimeSpan.Zero)),
            fates["2"]);
        Assert.Equal(new TodoistFate(TodoistTaskFate.Open), fates["3"]);
        Assert.Equal(new TodoistFate(TodoistTaskFate.Deleted), fates["4"]);
        Assert.Equal(new TodoistFate(TodoistTaskFate.Unknown), fates["5"]);
        Assert.DoesNotContain("9", fates.Keys);

        // A whole year back (366 days), in windows of at most 90
        // days, then one lookup each for the three not found
        // completed.
        var windows = handler.Seen
            .Select(s => s.Request.RequestUri!.AbsoluteUri)
            .Where(u => u.Contains("by_completion_date")
                && !u.Contains("cursor="))
            .ToList();
        Assert.Equal(5, windows.Count);
        Assert.Contains("until=2031-03-02T12%3A00%3A00Z", windows[0]);
        Assert.Contains("since=2030-02-28T12%3A00%3A00Z", windows[4]);
        Assert.Equal(3, handler.Seen.Count(
            s => s.Request.RequestUri!.AbsolutePath.StartsWith(
                "/api/v1/tasks/",
                StringComparison.Ordinal)
                && !s.Request.RequestUri.AbsolutePath.Contains("completed")));
    }

    [Fact]
    public async Task Fates_WhenCompletionsCannotBeRead_SaysUnknown()
    {
        var handler = new Handler(
            _ => Json("{}", HttpStatusCode.ServiceUnavailable));
        var client = new TodoistClient(new HttpClient(handler), "secret");

        var fates = await client.FatesAsync(["1", "2"], Now, default);

        Assert.All(
            fates.Values,
            f => Assert.Equal(TodoistTaskFate.Unknown, f.Fate));
        Assert.Equal(2, fates.Count);
    }

    [Fact]
    public async Task Fates_WhenALaterWindowFails_KeepsWhatWasFound()
    {
        var handler = new Handler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (!uri.Contains("/tasks/completed/by_completion_date"))
            {
                return Json("""{"id":"2","checked":false}""");
            }

            return uri.Contains("until=2031-03-02")
                ? Json(
                    """
                    {"items":[{"id":"1","checked":true,
                      "completed_at":"2031-02-20T08:00:00Z"}],
                     "next_cursor":null}
                    """)
                : Json("{}", HttpStatusCode.ServiceUnavailable);
        });
        var client = new TodoistClient(new HttpClient(handler), "secret");

        var fates = await client.FatesAsync(["1", "2"], Now, default);

        // Todoist did say the first was completed; the second could
        // have been completed in the window it could not read.
        Assert.Equal(TodoistTaskFate.Completed, fates["1"].Fate);
        Assert.Equal(TodoistTaskFate.Unknown, fates["2"].Fate);
        Assert.DoesNotContain(
            handler.Seen,
            s => s.Request.RequestUri!.AbsolutePath == "/api/v1/tasks/2");
    }

    [Fact]
    public async Task Fates_WhenTheNetworkFails_SaysUnknown()
    {
        var handler = new Handler(
            _ => throw new HttpRequestException("no route"));
        var client = new TodoistClient(new HttpClient(handler), "secret");

        var fates = await client.FatesAsync(["1"], Now, default);

        Assert.Equal(TodoistTaskFate.Unknown, fates["1"].Fate);
    }

    [Fact]
    public async Task Fates_OfNothing_AsksNothing()
    {
        var handler = new Handler(_ => Json("{}"));
        var client = new TodoistClient(new HttpClient(handler), "secret");

        var fates = await client.FatesAsync([], Now, default);

        Assert.Empty(fates);
        Assert.Empty(handler.Seen);
    }

    private static readonly DateTimeOffset LogSince =
        new(2031, 2, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset LogUntil =
        new(2031, 2, 5, 0, 0, 0, TimeSpan.Zero);

    private static string LogEvent(
        string type,
        string taskId,
        string at,
        string objectType = "item") =>
        $$"""
        { "id": 12345, "object_type": "{{objectType}}",
          "object_id": "{{taskId}}", "event_type": "{{type}}",
          "event_date": "{{at}}", "parent_project_id": "200",
          "parent_item_id": null, "initiator_id": null,
          "extra_data_id": null,
          "extra_data": { "content": "Task {{taskId}}",
                          "is_recurring": true,
                          "completed_due_date_local":
                            "2031-02-02T00:00:00" } }
        """;

    [Fact]
    public async Task CompletionEvents_FollowTheCursor_AndKeepOnlyCompletions()
    {
        var handler = new Handler(request =>
            request.RequestUri!.Query.Contains("cursor=next")
                ? Json($$"""
                    { "results": [
                        {{LogEvent(
                            "uncompleted",
                            "t1",
                            "2031-02-02T10:05:00Z")}}
                      ], "next_cursor": null }
                    """)
                : Json($$"""
                    { "results": [
                        {{LogEvent("completed", "t1", "2031-02-02T10:00:00Z")}},
                        {{LogEvent("added", "t2", "2031-02-02T11:00:00Z")}},
                        {{LogEvent("completed", "p1", "2031-02-02T11:00:00Z",
                            "project")}},
                        {{LogEvent("completed", "t3", "2031-01-31T23:59:00Z")}},
                        {{LogEvent("completed", "t4", "2031-02-05T00:00:00Z")}}
                      ], "next_cursor": "next" }
                    """));
        var client = new TodoistClient(new HttpClient(handler), "secret");

        var events = await client.CompletionEventsAsync(
            LogSince,
            LogUntil,
            default);

        Assert.NotNull(events);
        Assert.Equal(
            ["completed", "uncompleted"],
            events.Select(e => e.EventType));
        Assert.All(events, e => Assert.Equal("t1", e.ObjectId));
        Assert.True(events[0].IsRecurring);
        Assert.Equal(
            "2031-02-02T00:00:00",
            events[0].CompletedDueDateLocal);
        Assert.Equal(2, handler.Seen.Count);
        var query = Uri.UnescapeDataString(
            handler.Seen[0].Request.RequestUri!.Query);
        Assert.StartsWith(
            "https://api.todoist.com/api/v1/activities?",
            handler.Seen[0].Request.RequestUri!.ToString());
        Assert.Contains(
            "object_event_types=[\"item:completed\",\"item:uncompleted\"]",
            query);
        Assert.Contains("date_from=2031-02-01T00:00:00Z", query);
        Assert.Contains("date_to=2031-02-05T00:00:00Z", query);
        Assert.DoesNotContain("cursor=", query);
        Assert.Contains(
            "cursor=next",
            handler.Seen[1].Request.RequestUri!.Query);
    }

    private static (DateTimeOffset From, DateTimeOffset To) Range(
        HttpRequestMessage request)
    {
        var query = Uri.UnescapeDataString(request.RequestUri!.Query);
        string Value(string name) =>
            query.Split('&', '?')
                .Single(p => p.StartsWith(name + "=", StringComparison.Ordinal))
                [(name.Length + 1)..];
        return (
            DateTimeOffset.Parse(
                Value("date_from"),
                System.Globalization.CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(
                Value("date_to"),
                System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task CompletionEvents_AreReadAWeekAtATime()
    {
        var handler = new Handler(_ => Json(
            """{ "results": [], "next_cursor": null }"""));
        var client = new TodoistClient(new HttpClient(handler), "secret");

        var events = await client.CompletionEventsAsync(
            LogSince,
            LogSince.AddDays(15),
            default);

        Assert.Empty(events!);
        Assert.Equal(
            [
                (LogSince, LogSince.AddDays(7)),
                (LogSince.AddDays(7), LogSince.AddDays(14)),
                (LogSince.AddDays(14), LogSince.AddDays(15)),
            ],
            handler.Seen.Select(seen => Range(seen.Request)));
    }

    [Fact]
    public async Task CompletionEvents_AskForWholeSeconds()
    {
        var handler = new Handler(_ => Json(
            """{ "results": [], "next_cursor": null }"""));
        var client = new TodoistClient(new HttpClient(handler), "secret");

        await client.CompletionEventsAsync(
            LogSince.AddMilliseconds(300),
            LogUntil.AddMilliseconds(500),
            default);

        Assert.Equal(
            (LogSince, LogUntil.AddSeconds(1)),
            Range(Assert.Single(handler.Seen).Request));
    }

    /// <summary>200 events that are not completions.</summary>
    private static string FullPage(DateTimeOffset at) =>
        "{ \"results\": ["
        + string.Join(
            ",",
            Enumerable.Repeat(
                LogEvent(
                    "added",
                    "t9",
                    at.ToString(
                        "yyyy-MM-dd'T'HH:mm:ss'Z'",
                        System.Globalization.CultureInfo.InvariantCulture)),
                200))
        + "], \"next_cursor\": null }";

    [Fact]
    public async Task CompletionEvents_AFullLastPage_IsReadAgainInHalves()
    {
        var handler = new Handler(request =>
        {
            var (from, to) = Range(request);
            return to - from > TimeSpan.FromDays(2)
                ? Json(FullPage(from))
                : Json($$"""
                    { "results": [
                        {{LogEvent("completed", "t1",
                            from.AddHours(1).ToString(
                                "yyyy-MM-dd'T'HH:mm:ss'Z'",
                                System.Globalization.CultureInfo
                                    .InvariantCulture))}}
                      ], "next_cursor": null }
                    """);
        });
        var client = new TodoistClient(new HttpClient(handler), "secret");

        var events = await client.CompletionEventsAsync(
            LogSince,
            LogUntil,
            default);

        Assert.Equal(2, events!.Count);
        Assert.Equal(
            [
                (LogSince, LogUntil),
                (LogSince, LogSince.AddDays(2)),
                (LogSince.AddDays(2), LogUntil),
            ],
            handler.Seen.Select(seen => Range(seen.Request)));
    }

    [Fact]
    public async Task CompletionEvents_ADenseHour_IsSplitFurther()
    {
        var handler = new Handler(request =>
        {
            var (from, to) = Range(request);
            return to - from > TimeSpan.FromMinutes(20)
                ? Json(FullPage(from))
                : Json($$"""
                    { "results": [
                        {{LogEvent("completed", "t1",
                            from.ToString(
                                "yyyy-MM-dd'T'HH:mm:ss'Z'",
                                System.Globalization.CultureInfo
                                    .InvariantCulture))}}
                      ], "next_cursor": null }
                    """);
        });
        var client = new TodoistClient(new HttpClient(handler), "secret");

        var events = await client.CompletionEventsAsync(
            LogSince,
            LogSince.AddHours(1),
            default);

        // 60, then 30 and 30, then four windows of 15 minutes.
        Assert.Equal(4, events!.Count);
        Assert.Equal(7, handler.Seen.Count);
    }

    [Fact]
    public async Task CompletionEvents_AlwaysFull_AreNull()
    {
        var handler = new Handler(
            request => Json(FullPage(Range(request).From)));
        var client = new TodoistClient(new HttpClient(handler), "secret");

        Assert.Null(await client.CompletionEventsAsync(
            LogSince,
            LogUntil,
            default));
    }

    [Fact]
    public async Task CompletionEvents_WhenAPageFails_AreNull()
    {
        var handler = new Handler(request =>
            request.RequestUri!.Query.Contains("cursor=next")
                ? Json("{}", HttpStatusCode.InternalServerError)
                : Json($$"""
                    { "results": [
                        {{LogEvent("completed", "t1", "2031-02-02T10:00:00Z")}}
                      ], "next_cursor": "next" }
                    """));
        var client = new TodoistClient(new HttpClient(handler), "secret");

        Assert.Null(await client.CompletionEventsAsync(
            LogSince,
            LogUntil,
            default));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "next_cursor": null }""")]
    [InlineData("""{ "results": [], "next_cursor": "again" }""")]
    public async Task CompletionEvents_WhenTheAnswerMakesNoSense_AreNull(
        string answer)
    {
        var handler = new Handler(_ => Json(answer));
        var client = new TodoistClient(new HttpClient(handler), "secret");

        Assert.Null(await client.CompletionEventsAsync(
            LogSince,
            LogUntil,
            default));
        Assert.True(handler.Seen.Count <= 2);
    }

    [Fact]
    public async Task CompletionEvents_WhenTheNetworkFails_AreNull()
    {
        var handler = new Handler(
            _ => throw new HttpRequestException("no network"));
        var client = new TodoistClient(new HttpClient(handler), "secret");

        Assert.Null(await client.CompletionEventsAsync(
            LogSince,
            LogUntil,
            default));
    }
}
