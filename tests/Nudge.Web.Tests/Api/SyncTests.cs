using System.Net;
using System.Text.Json.Nodes;

namespace Nudge.Web.Tests.Api;

/// <summary>GET /api/sync: everything once, then what changed.
/// </summary>
public sealed class SyncTests : IDisposable
{
    /// <summary>The days nextOccurrences covers.</summary>
    private const int NextWindowDays = 14;

    private readonly Api _api = new();

    public void Dispose()
    {
        _api.Dispose();
    }

    private async Task<JsonNode> SyncAsync(long? after = null)
    {
        return await _api.GetAsync(
            after is null ? "/api/sync" : $"/api/sync?after={after}");
    }

    private static long Cursor(JsonNode sync)
    {
        return sync["cursor"]!.GetValue<long>();
    }

    private static List<string> Ids(
        JsonNode sync,
        string list)
    {
        return sync[list]!.AsArray()
            .Select(
                entry => entry is JsonObject row
                    ? row["id"]!.GetValue<string>()
                    : entry!.GetValue<string>())
            .ToList();
    }

    private static List<string> Titles(JsonNode sync)
    {
        return sync["items"]!.AsArray()
            .Select(item => item!["title"]!.GetValue<string>())
            .ToList();
    }

    private async Task<string> ItemAsync(string title)
    {
        var item = await _api.CreateItemAsync($$"""{"title":"{{title}}"}""");
        return item["id"]!.GetValue<string>();
    }

    [Fact]
    public async Task Full_HasOpenItemsProjectsAndContexts()
    {
        var garden = await _api.CreateProjectAsync("Garden");
        var errands = await _api.CreateContextAsync("errands");
        await ItemAsync("Buy compost");
        var done = await ItemAsync("Rake the leaves");
        var last = await _api.SendAsync(
            "POST",
            $"/api/items/{done}/complete",
            "{}");

        var sync = await SyncAsync();

        Assert.True(sync["full"]!.GetValue<bool>());
        Assert.Equal(last.ChangeId, Cursor(sync));
        Assert.Equal(["Buy compost"], Titles(sync));
        Assert.Equal([garden], Ids(sync, "projects"));
        Assert.Equal([errands], Ids(sync, "contexts"));
        Assert.Empty(sync["itemsGone"]!.AsArray());
    }

    [Fact]
    public async Task ReminderTimes_AreWorkedOutInTheOwnersZone()
    {
        var weekly = await _api.CreateWeeklyAsync();
        await ItemAsync("No reminders here");

        var sync = await SyncAsync();

        Assert.Equal(
            NudgeWebFactory.TimeZone,
            sync["timeZone"]!.GetValue<string>());
        var times = sync["reminderTimes"]!.AsArray()
            .Select(t => t!["fireAt"]!.GetValue<string>())
            .Order(StringComparer.Ordinal)
            .ToList();

        // 30 minutes before 14:30 in New York on 20 November (EST),
        // and the fixed instant.
        Assert.Equal(["2026-11-19T14:00:00Z", "2026-11-20T19:00:00Z"], times);
        Assert.All(
            sync["reminderTimes"]!.AsArray(),
            t => Assert.Equal(
                weekly["id"]!.GetValue<string>(),
                t!["itemId"]!.GetValue<string>()));
    }

    [Fact]
    public async Task ReminderTimes_LeaveOutARelativeReminderWithNoDueDate()
    {
        await _api.CreateItemAsync(
            """{"title":"Buy compost","reminders":[{"offsetMinutes":-30}]}""");

        var sync = await SyncAsync();

        Assert.Empty(sync["reminderTimes"]!.AsArray());
    }

    [Fact]
    public async Task Full_OnAnEmptyDatabase_HasCursorZero()
    {
        var sync = await SyncAsync();

        Assert.Equal(0, Cursor(sync));
        Assert.Empty(sync["items"]!.AsArray());
    }

    [Fact]
    public async Task Delta_WithNothingNew_IsEmptyAndKeepsTheCursor()
    {
        await ItemAsync("Buy compost");
        var cursor = Cursor(await SyncAsync());

        var sync = await SyncAsync(cursor);

        Assert.False(sync["full"]!.GetValue<bool>());
        Assert.Equal(cursor, Cursor(sync));
        foreach (var list in new[]
                 {
                     "items", "projects", "contexts",
                     "itemsGone", "projectsGone", "contextsGone",
                 })
        {
            Assert.Empty(sync[list]!.AsArray());
        }
    }

    [Fact]
    public async Task Delta_HasOnlyTheItemThatChanged()
    {
        var compost = await ItemAsync("Buy compost");
        await ItemAsync("Rake the leaves");
        var cursor = Cursor(await SyncAsync());

        await _api.WriteAsync(
            "PATCH",
            $"/api/items/{compost}",
            """{"title":"Buy more compost"}""");
        var sync = await SyncAsync(cursor);

        Assert.Equal(["Buy more compost"], Titles(sync));
        Assert.True(Cursor(sync) > cursor);
        Assert.Empty(sync["itemsGone"]!.AsArray());
    }

    [Fact]
    public async Task Delta_CompletedItemIsGone_AndUndoBringsItBack()
    {
        var compost = await ItemAsync("Buy compost");
        var cursor = Cursor(await SyncAsync());

        var completed = await _api.SendAsync(
            "POST",
            $"/api/items/{compost}/complete",
            "{}");
        var afterComplete = await SyncAsync(cursor);
        await _api.WriteAsync(
            "POST",
            $"/api/changes/{completed.ChangeId}/undo");
        var afterUndo = await SyncAsync(Cursor(afterComplete));

        Assert.Empty(afterComplete["items"]!.AsArray());
        Assert.Equal([compost], Ids(afterComplete, "itemsGone"));
        Assert.Equal(["Buy compost"], Titles(afterUndo));
        Assert.Empty(afterUndo["itemsGone"]!.AsArray());
    }

    [Fact]
    public async Task Delta_RepeatingItemCompleted_ComesWithItsNextDate()
    {
        var weekly = await _api.CreateWeeklyAsync();
        var id = weekly["id"]!.GetValue<string>();
        var cursor = Cursor(await SyncAsync());

        await _api.WriteAsync(
            "POST",
            $"/api/items/{id}/complete",
            """{"occurrence":"2026-11-20"}""");
        var sync = await SyncAsync(cursor);

        var item = Assert.Single(sync["items"]!.AsArray())!;
        Assert.Equal(
            "2026-11-27",
            item["due"]!["date"]!.GetValue<string>());
        Assert.Equal(2, item["reminders"]!.AsArray().Count);
    }

    private static List<string> Spans(JsonNode sync)
    {
        return sync["nextOccurrences"]!.AsArray()
            .Select(
                span => span!["from"]!.GetValue<string>()
                    + ".." + span["through"]!.GetValue<string>()
                    + " -> " + (span["next"]?.GetValue<string>() ?? "end"))
            .ToList();
    }

    [Fact]
    public async Task NextOccurrences_FixedSchedule_ByTheDayItIsDone()
    {
        // Today is Friday 13 November; the occurrence is the 20th.
        var weekly = await _api.CreateWeeklyAsync();
        await ItemAsync("Does not repeat");

        var sync = await SyncAsync();

        // Done by the 20th: the 27th. Done late, it skips the
        // Fridays missed.
        Assert.Equal(
            [
                "2026-11-13..2026-11-26 -> 2026-11-27",
            ],
            Spans(sync));
        Assert.All(
            sync["nextOccurrences"]!.AsArray(),
            span => Assert.Equal(
                weekly["id"]!.GetValue<string>(),
                span!["itemId"]!.GetValue<string>()));
    }

    [Fact]
    public async Task NextOccurrences_DoneLate_SkipTheMissedOnes()
    {
        await _api.CreateItemAsync(
            """
            {
              "title": "Take out the bins",
              "due": { "date": "2026-11-10" },
              "repeat": { "rule": "FREQ=WEEKLY;BYDAY=TU",
                          "mode": "fixedSchedule" }
            }
            """);

        var sync = await SyncAsync();

        // Friday 13th to Monday 16th: Tuesday 17th; from Tuesday
        // 17th on, the Tuesday after.
        Assert.Equal(
            [
                "2026-11-13..2026-11-16 -> 2026-11-17",
                "2026-11-17..2026-11-23 -> 2026-11-24",
                "2026-11-24..2026-11-26 -> 2026-12-01",
            ],
            Spans(sync));
    }

    [Fact]
    public async Task NextOccurrences_AfterCompletion_CountFromTheDayDone()
    {
        await _api.CreateItemAsync(
            """
            {
              "title": "Clean the filter",
              "due": { "date": "2026-11-13" },
              "repeat": { "rule": "FREQ=DAILY;INTERVAL=10",
                          "mode": "afterCompletion" }
            }
            """);

        var spans = Spans(await SyncAsync());

        Assert.Equal(NextWindowDays, spans.Count);
        Assert.Equal("2026-11-13..2026-11-13 -> 2026-11-23", spans[0]);
        Assert.Equal("2026-11-26..2026-11-26 -> 2026-12-06", spans[^1]);
    }

    [Fact]
    public async Task NextOccurrences_SeriesThatEnds_HasNoNext()
    {
        await _api.CreateItemAsync(
            """
            {
              "title": "Physio exercises",
              "due": { "date": "2026-11-13" },
              "repeat": { "rule": "FREQ=DAILY;UNTIL=20261113",
                          "mode": "fixedSchedule" }
            }
            """);

        var sync = await SyncAsync();

        Assert.Equal(["2026-11-13..2026-11-26 -> end"], Spans(sync));
    }

    [Fact]
    public async Task Delta_RepeatingItemCompleted_ComesWithItsNextOccurrences()
    {
        var weekly = await _api.CreateWeeklyAsync();
        var id = weekly["id"]!.GetValue<string>();
        var cursor = Cursor(await SyncAsync());

        await _api.WriteAsync(
            "POST",
            $"/api/items/{id}/complete",
            """{"occurrence":"2026-11-20"}""");
        var sync = await SyncAsync(cursor);

        Assert.Equal(
            [
                "2026-11-13..2026-11-26 -> 2026-12-04",
            ],
            Spans(sync));
    }

    [Fact]
    public async Task Delta_DeletedProject_IsGoneWithItsItems()
    {
        var garden = await _api.CreateProjectAsync("Garden");
        var item = await _api.CreateItemAsync(
            $$"""{"title":"Buy compost","projectId":"{{garden}}"}""");
        var cursor = Cursor(await SyncAsync());

        await _api.SendAsync("DELETE", $"/api/projects/{garden}");
        var sync = await SyncAsync(cursor);

        Assert.Equal([garden], Ids(sync, "projectsGone"));
        Assert.Equal(
            [item["id"]!.GetValue<string>()],
            Ids(sync, "itemsGone"));
    }

    [Fact]
    public async Task Delta_NewProjectUnderAnUnchangedParent_KeepsItsParent()
    {
        var house = await _api.CreateProjectAsync("House");
        var cursor = Cursor(await SyncAsync());

        var kitchen = await _api.CreateProjectAsync("Kitchen", house);
        var sync = await SyncAsync(cursor);

        var project = Assert.Single(sync["projects"]!.AsArray())!;
        Assert.Equal(kitchen, project["id"]!.GetValue<string>());
        Assert.Equal(house, project["parentId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Delta_ContextBroughtBack_SendsItsItemsAgain()
    {
        var errands = await _api.CreateContextAsync("errands");
        var compost = await ItemAsync("Buy compost");
        await _api.WriteAsync(
            "PUT",
            $"/api/items/{compost}/contexts/{errands}");
        var deleted = await _api.SendAsync(
            "DELETE",
            $"/api/contexts/{errands}");
        var cursor = Cursor(await SyncAsync());

        await _api.WriteAsync(
            "POST",
            $"/api/changes/{deleted.ChangeId}/undo");
        var sync = await SyncAsync(cursor);

        Assert.Equal([errands], Ids(sync, "contexts"));
        var item = Assert.Single(sync["items"]!.AsArray())!;
        Assert.Equal(
            [errands],
            item["contextIds"]!.AsArray()
                .Select(id => id!.GetValue<string>())
                .ToList());
    }

    [Fact]
    public async Task Delta_RenamedContext_IsSent()
    {
        var errands = await _api.CreateContextAsync("errands");
        var cursor = Cursor(await SyncAsync());

        await _api.WriteAsync(
            "PATCH",
            $"/api/contexts/{errands}",
            """{"name":"out"}""");
        var sync = await SyncAsync(cursor);

        Assert.Equal([errands], Ids(sync, "contexts"));
        Assert.Empty(sync["items"]!.AsArray());
    }

    [Fact]
    public async Task Delta_ReminderAddedOrRemoved_SendsItsItem()
    {
        var compost = await ItemAsync("Buy compost");
        var cursor = Cursor(await SyncAsync());

        var added = await _api.WriteAsync(
            "POST",
            $"/api/items/{compost}/reminders",
            """{"at":"2026-11-19T14:00:00Z"}""");
        var afterAdd = await SyncAsync(cursor);
        var reminder = added["reminders"]!.AsArray()
            .Single()!["id"]!.GetValue<string>();
        await _api.WriteAsync(
            "DELETE",
            $"/api/items/{compost}/reminders/{reminder}");
        var afterRemove = await SyncAsync(Cursor(afterAdd));

        Assert.Single(
            Assert.Single(afterAdd["items"]!.AsArray())!["reminders"]!
                .AsArray());
        Assert.Empty(
            Assert.Single(afterRemove["items"]!.AsArray())!["reminders"]!
                .AsArray());
    }

    [Fact]
    public async Task Delta_ContextTakenOffAnItem_SendsTheItem()
    {
        var errands = await _api.CreateContextAsync("errands");
        var compost = await ItemAsync("Buy compost");
        await _api.WriteAsync(
            "PUT",
            $"/api/items/{compost}/contexts/{errands}");
        var cursor = Cursor(await SyncAsync());

        await _api.WriteAsync(
            "DELETE",
            $"/api/items/{compost}/contexts/{errands}");
        var sync = await SyncAsync(cursor);

        var item = Assert.Single(sync["items"]!.AsArray())!;
        Assert.Empty(item["contextIds"]!.AsArray());
    }

    [Fact]
    public async Task CursorAheadOfTheServer_GivesAFullAnswer()
    {
        await ItemAsync("Buy compost");
        var cursor = Cursor(await SyncAsync());

        var sync = await SyncAsync(cursor + 1000);

        Assert.True(sync["full"]!.GetValue<bool>());
        Assert.Equal(cursor, Cursor(sync));
        Assert.Equal(["Buy compost"], Titles(sync));
    }

    [Fact]
    public async Task Check_OfTheSameChange_GivesADelta()
    {
        await ItemAsync("Buy compost");
        var first = await SyncAsync();
        var cursor = Cursor(first);
        var check = first["cursorCheck"]!.GetValue<long>();
        await ItemAsync("Rake the leaves");

        var sync = await _api.GetAsync(
            $"/api/sync?after={cursor}&check={check}");

        Assert.False(sync["full"]!.GetValue<bool>());
        Assert.Equal(["Rake the leaves"], Titles(sync));
        Assert.NotNull(sync["cursorCheck"]);
    }

    [Fact]
    public async Task Check_OfAnotherChange_GivesAFullAnswer()
    {
        // As after a restore: the cursor's number now names a change
        // made at another time.
        await ItemAsync("Buy compost");
        var first = await SyncAsync();
        var cursor = Cursor(first);
        var check = first["cursorCheck"]!.GetValue<long>();
        await ItemAsync("Rake the leaves");

        var sync = await _api.GetAsync(
            $"/api/sync?after={cursor}&check={check + 1}");

        Assert.True(sync["full"]!.GetValue<bool>());
        Assert.Equal(
            ["Buy compost", "Rake the leaves"],
            Titles(sync).Order().ToList());
    }

    [Fact]
    public async Task CursorZero_HasNoCheck()
    {
        var sync = await SyncAsync();

        Assert.Null(sync["cursorCheck"]);
    }

    [Theory]
    [InlineData("?after=1&check=soon")]
    [InlineData("?after=soon")]
    [InlineData("?after=-1")]
    [InlineData("?since=1")]
    public async Task BadQuery_IsRefused(string query)
    {
        var reply = await _api.SendAsync("GET", "/api/sync" + query);

        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
    }
}
