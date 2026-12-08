using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Nudge.Web.Data;
using Nudge.Web.Import;

namespace Nudge.Web.Tests.Import;

/// <summary>
/// The <c>import todoist</c> command line, on a database file of its
/// own and an invented Todoist account.
/// </summary>
public sealed class ImportCommandTests : IDisposable
{
    private const string Token = "0123456789abcdef-invented-token";

    private readonly string _path = Path.Combine(
        Path.GetTempPath(),
        $"nudge-import-test-{Guid.NewGuid():N}.db");

    private readonly FakeTodoist _todoist = new(FakeTodoist.Account);

    private readonly List<string> _tokensUsed = [];

    public ImportCommandTests()
    {
        using var db = Context();
        DatabaseSetup.Prepare($"Data Source={_path}", db);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try
            {
                File.Delete(_path + suffix);
            }
            catch (IOException)
            {
                // Still in use; the temporary folder gets cleaned.
            }
        }
    }

    private NudgeDbContext Context()
    {
        return new NudgeDbContext(
            new DbContextOptionsBuilder<NudgeDbContext>()
                .UseSqlite($"Data Source={_path}")
                .Options);
    }

    private async Task<(int Exit, string Output, string Error)> RunAsync(
        string? token,
        Func<string?>? readToken,
        params string[] args)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Nudge"] = $"Data Source={_path}",
            ["Nudge:TimeZone"] = "America/Chicago",
        };
        if (token is not null)
        {
            settings[ImportCommand.TokenVariable] = token;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = await ImportCommand.RunAsync(
            args,
            configuration,
            new Production(),
            output,
            error,
            new FixedClock(
                new DateTimeOffset(2031, 3, 1, 12, 0, 0, TimeSpan.Zero)),
            used =>
            {
                _tokensUsed.Add(used);
                return _todoist;
            },
            readToken ?? (() => null));
        return (exit, output.ToString(), error.ToString());
    }

    private int Count(string table)
    {
        using var connection = new SqliteConnection(
            $"Data Source={_path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    [Fact]
    public async Task WithoutApply_ReportsAndKeepsNothing()
    {
        var (exit, output, error) = await RunAsync(Token, null, "todoist");

        Assert.Equal(0, exit);
        Assert.Contains("Dry run", error);
        Assert.StartsWith("result\twhat\t", output);
        Assert.Contains("created\titem\t1001\tWater plants\t", output);
        Assert.Equal(0, Count("Items"));
        Assert.Equal(0, Count("TodoistLinks"));
        Assert.Equal(0, Count("Changes"));
    }

    [Fact]
    public async Task WithApply_ImportsAsOneChange()
    {
        var (exit, _, error) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply",
            "--someday",
            "Garden");

        Assert.True(exit == 0, error);
        Assert.Contains("Imported as change", error);
        Assert.Equal(6, Count("Items"));
        Assert.Equal(1, Count("Changes"));
        await using var db = Context();
        Assert.Equal(
            Core.ItemState.Someday,
            db.Items.Single(i => i.Title == "Seed list").State);

        // A second run, with the same flags, finds nothing to do.
        var (again, _, said) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply",
            "--someday",
            "Garden");
        Assert.Equal(0, again);
        Assert.Contains("Nothing to change", said);
        Assert.Equal(1, Count("Changes"));
    }

    [Fact]
    public async Task ADryRunAfterAnImport_ShowsWhatWouldChange()
    {
        await RunAsync(Token, null, "todoist", "--apply");
        _todoist.Snapshot = TodoistSnapshot.Parse(
            FakeTodoist.Account.Replace(
                "\"Buy stamps\"",
                "\"Buy stamps today\"",
                StringComparison.Ordinal));

        var (exit, output, error) = await RunAsync(Token, null, "todoist");

        Assert.Equal(0, exit);
        Assert.Contains("updated\titem\t1000\tBuy stamps today\ttitle", output);
        Assert.Contains("Dry run", error);
        Assert.Equal(1, Count("Changes"));
        await using var db = Context();
        Assert.Single(db.Items, i => i.Title == "Buy stamps");
    }

    [Fact]
    public async Task TheTokenIsUsedButNeverShown()
    {
        var (_, output, error) = await RunAsync(
            null,
            () => Token,
            "todoist");

        Assert.Equal([Token], _tokensUsed);
        Assert.DoesNotContain(Token, output);
        Assert.DoesNotContain(Token, error);
    }

    [Fact]
    public async Task WithoutAToken_Refuses()
    {
        var (exit, _, error) = await RunAsync(null, () => "  ", "todoist");

        Assert.Equal(ImportCommand.Refused, exit);
        Assert.Contains(ImportCommand.TokenVariable, error);
        Assert.Empty(_tokensUsed);
    }

    [Theory]
    [InlineData]
    [InlineData("asana")]
    [InlineData("todoist", "--force")]
    [InlineData("todoist", "--someday")]
    public async Task OtherArguments_ShowTheUsage(params string[] args)
    {
        var (exit, output, error) = await RunAsync(Token, null, args);

        Assert.Equal(ImportCommand.UsageError, exit);
        Assert.Empty(output);
        Assert.Contains("Usage:", error);
    }

    [Fact]
    public async Task WhenTodoistCannotBeRead_NothingIsWritten()
    {
        var (exit, _, error) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply");
        Assert.Equal(0, exit);

        var failing = new FailingTodoist();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Nudge"] = $"Data Source={_path}",
                    ["Nudge:TimeZone"] = "America/Chicago",
                    [ImportCommand.TokenVariable] = Token,
                })
            .Build();
        using var output = new StringWriter();
        using var said = new StringWriter();
        var refused = await ImportCommand.RunAsync(
            ["todoist", "--apply"],
            configuration,
            new Production(),
            output,
            said,
            TimeProvider.System,
            _ => failing,
            () => null);

        Assert.Equal(ImportCommand.Refused, refused);
        Assert.Contains("did not accept", said.ToString());
        Assert.Equal(1, Count("Changes"));
        Assert.DoesNotContain(Token, error);
        Assert.DoesNotContain(Token, said.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDatabaseIsFreeBeforeTheReportIsWritten(bool apply)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Nudge"] = $"Data Source={_path}",
                    ["Nudge:TimeZone"] = "America/Chicago",
                    [ImportCommand.TokenVariable] = Token,
                })
            .Build();
        using var output = new WriteProbe(_path);
        using var error = new StringWriter();

        var exit = await ImportCommand.RunAsync(
            apply ? ["todoist", "--apply"] : ["todoist"],
            configuration,
            new Production(),
            output,
            error,
            new FixedClock(
                new DateTimeOffset(2031, 3, 1, 12, 0, 0, TimeSpan.Zero)),
            _ => _todoist,
            () => null);

        Assert.Equal(0, exit);
        Assert.True(output.WasFree);
    }

    /// <summary>On its first line, tries to take SQLite's write lock
    /// from a connection of its own, as the app would.</summary>
    private sealed class WriteProbe(string path) : StringWriter
    {
        public bool? WasFree { get; private set; }

        public override Task WriteLineAsync(string? value)
        {
            WasFree ??= Free();
            return base.WriteLineAsync(value);
        }

        private bool Free()
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandTimeout = 1;
            command.CommandText = "BEGIN IMMEDIATE; ROLLBACK;";
            try
            {
                command.ExecuteNonQuery();
                return true;
            }
            catch (SqliteException)
            {
                return false;
            }
        }
    }

    /// <summary>An invented export: one task gone from Todoist,
    /// completed twice.</summary>
    private string ExportZip()
    {
        var path = _path + ".zip";
        using (var zip = System.IO.Compression.ZipFile.Open(
                   path,
                   System.IO.Compression.ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(
                zip.CreateEntry("archive/activities_0000.json").Open());
            writer.Write(
                """
                [
                  {"id": 2, "object_type": "item", "event_type": "completed",
                   "object_id": "g1o2n3e4t5a6s7k8",
                   "event_date": "2026-05-01T12:00:00.000000Z",
                   "parent_project_id": null,
                   "extra_data": {"content": "Sharpen tools"}},
                  {"id": 1, "object_type": "item", "event_type": "completed",
                   "object_id": "g1o2n3e4t5a6s7k8",
                   "event_date": "2026-04-01T12:00:00.000000Z",
                   "parent_project_id": null,
                   "extra_data": {"content": "Sharpen tools"}}
                ]
                """);
        }

        return path;
    }

    [Fact]
    public async Task History_BeforeTheStateImport_Refuses()
    {
        var zip = ExportZip();

        var (exit, _, error) = await RunAsync(
            null,
            null,
            "todoist-history",
            zip,
            "--apply");

        Assert.Equal(ImportCommand.Refused, exit);
        Assert.Contains("import todoist --apply", error);
        Assert.Equal(0, Count("Items"));
        File.Delete(zip);
    }

    [Fact]
    public async Task History_DryRun_ThenApply_ThenAgain()
    {
        var zip = ExportZip();
        var (imported, _, _) = await RunAsync(Token, null, "todoist", "--apply");
        Assert.Equal(0, imported);
        var items = Count("Items");
        var completions = Count("Completions");

        var (dry, output, error) = await RunAsync(
            null,
            null,
            "todoist-history",
            zip);

        Assert.True(dry == 0, error);
        Assert.Contains("Dry run", error);
        Assert.Contains(
            "created	history	g1o2n3e4t5a6s7k8	Sharpen tools	",
            output);
        Assert.Equal(items, Count("Items"));
        Assert.Equal(completions, Count("Completions"));

        var (applied, _, said) = await RunAsync(
            null,
            null,
            "todoist-history",
            "--apply",
            zip);

        Assert.True(applied == 0, said);
        Assert.Contains("Imported as change", said);
        Assert.Equal(items + 1, Count("Items"));
        Assert.Equal(completions + 2, Count("Completions"));

        var (again, _, last) = await RunAsync(
            null,
            null,
            "todoist-history",
            zip,
            "--apply");

        Assert.Equal(0, again);
        Assert.Contains("Nothing to change", last);
        Assert.Equal(completions + 2, Count("Completions"));
        File.Delete(zip);
    }

    [Theory]
    [InlineData("todoist-history")]
    [InlineData("todoist-history", "--apply")]
    [InlineData("todoist-history", "a.zip", "b.zip")]
    [InlineData("todoist-history", "a.zip", "--apply", "--apply")]
    [InlineData("todoist-history", "--someday", "a.zip")]
    public async Task History_OtherArguments_ShowTheUsage(params string[] args)
    {
        var (exit, _, error) = await RunAsync(null, null, args);

        Assert.Equal(ImportCommand.UsageError, exit);
        Assert.Contains("import todoist-history ZIP", error);
    }

    [Fact]
    public async Task History_FromAFileThatIsNotAnExport_Refuses()
    {
        var path = _path + ".txt";
        await File.WriteAllTextAsync(path, "not a zip");

        var (exit, _, error) = await RunAsync(
            null,
            null,
            "todoist-history",
            path);

        Assert.Equal(ImportCommand.Refused, exit);
        Assert.Contains("Could not read the export", error);
        File.Delete(path);
    }

    /// <summary>An event of the account's activity log.</summary>
    private static TodoistActivity LogEvent(
        string type,
        string taskId,
        string at,
        string content,
        bool repeating = false) =>
        System.Text.Json.JsonSerializer.Deserialize<TodoistActivity>(
            $$"""
            { "id": 4242, "object_type": "item",
              "object_id": "{{taskId}}", "event_type": "{{type}}",
              "event_date": "{{at}}", "parent_project_id": "200",
              "extra_data": { "content": "{{content}}",
                              "is_recurring": {{Json(repeating)}} } }
            """)!;

    private static string Json(bool value) => value ? "true" : "false";

    private async Task<(Core.Item Item, List<Core.Completion> Completions)>
        ItemAsync(string title)
    {
        await using var db = Context();
        var item = await db.Items
            .IgnoreQueryFilters()
            .SingleAsync(item => item.Title == title);
        var completions = await db.Completions
            .Where(c => c.ItemId == item.Id)
            .ToListAsync();
        return (item, completions);
    }

    [Fact]
    public async Task CompletionsSinceTheExport_ComeInTheSameChange()
    {
        _todoist.Events =
        [
            LogEvent("completed", "1001", "2031-02-20T13:00:00Z",
                "Water plants", repeating: true),
            LogEvent("completed", "1001", "2031-02-22T13:00:00Z",
                "Water plants", repeating: true),
            LogEvent("completed", "1001", "2031-02-24T13:00:00Z",
                "Water plants", repeating: true),
            LogEvent("uncompleted", "1001", "2031-02-24T13:05:00Z",
                "Water plants"),
        ];

        var (dry, output, error) = await RunAsync(Token, null, "todoist");

        Assert.True(dry == 0, error);
        Assert.Contains(
            "completions recorded\titem\t1001\tWater plants\t2 completions",
            output);
        Assert.Contains("events 3; taken back 1;", error);
        Assert.Equal(0, Count("Completions"));
        var (since, until) = Assert.Single(_todoist.EventsAsked);
        Assert.Equal(ImportCommand.CompletionsSince, since);
        Assert.Equal(
            new DateTimeOffset(2031, 3, 1, 12, 1, 0, TimeSpan.Zero),
            until);

        var (applied, _, said) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply");

        Assert.True(applied == 0, said);
        Assert.Equal(1, Count("Changes"));
        var (plants, plantsDone) = await ItemAsync("Water plants");
        Assert.Equal(2, plantsDone.Count);
        Assert.False(plants.IsCompleted);

        // Run again: the same completions are already there.
        var (again, _, last) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply");

        Assert.Equal(0, again);
        Assert.Contains("Nothing to change", last);
        Assert.Contains("already there 2;", last);
        Assert.Equal(2, Count("Completions"));
    }

    [Fact]
    public async Task ATaskCompletedInTodoist_IsRecordedOnce()
    {
        Assert.Equal(
            0,
            (await RunAsync(Token, null, "todoist", "--apply")).Exit);
        _todoist.Snapshot = _todoist.Snapshot with
        {
            Items = [.. _todoist.Snapshot.Items.Where(t => t.Id != "1000")],
        };
        _todoist.Fates["1000"] = new TodoistFate(
            TodoistTaskFate.Completed,
            new DateTimeOffset(2031, 2, 28, 9, 0, 0, TimeSpan.Zero));
        _todoist.Events =
        [
            LogEvent("completed", "1000", "2031-02-28T09:00:20Z",
                "Buy stamps"),
        ];

        var (exit, output, error) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply");

        Assert.True(exit == 0, error);
        Assert.Contains("completed\titem\t1000\tBuy stamps", output);
        var (stamps, stampsDone) = await ItemAsync("Buy stamps");
        Assert.True(stamps.IsCompleted);
        var completion = Assert.Single(stampsDone);
        Assert.Equal(
            new DateTimeOffset(2031, 2, 28, 9, 0, 0, TimeSpan.Zero),
            completion.CompletedAt);
        Assert.Contains("already there 1;", error);
    }

    [Fact]
    public async Task ACompletionOfAnItemLeftOpenHere_IsLeftForTheStateImport()
    {
        Assert.Equal(
            0,
            (await RunAsync(Token, null, "todoist", "--apply")).Exit);

        // Gone from Todoist, but Todoist cannot say what became of it,
        // so the state import leaves the item open.
        _todoist.Snapshot = _todoist.Snapshot with
        {
            Items = [.. _todoist.Snapshot.Items.Where(t => t.Id != "1000")],
        };
        _todoist.Events =
        [
            LogEvent("completed", "1000", "2031-02-28T09:00:00Z",
                "Buy stamps"),
        ];

        var (exit, output, error) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply");

        Assert.True(exit == 0, error);
        Assert.Contains(
            "completions skipped\titem\t1000\tBuy stamps\tnot open and"
            + " repeating in Todoist now; 1 completion not recorded, as"
            + " completing the item records it (still open here)",
            output);
        Assert.Contains("of finished tasks 1;", error);
        var (stamps, stampsDone) = await ItemAsync("Buy stamps");
        Assert.False(stamps.IsCompleted);
        Assert.Empty(stampsDone);
    }

    [Fact]
    public async Task ATaskCompletedThenDeletedInTodoist_BecomesAFinishedItem()
    {
        _todoist.Events =
        [
            LogEvent("completed", "1999", "2031-02-10T18:00:00Z",
                "Mail the parcel"),
        ];

        var (exit, output, error) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply");

        Assert.True(exit == 0, error);
        Assert.Contains(
            "completions created\thistory\t1999\tMail the parcel",
            output);
        var (parcel, parcelDone) = await ItemAsync("Mail the parcel");
        Assert.True(parcel.IsCompleted);
        Assert.Single(parcelDone);
        Assert.Equal(7, Count("Items"));
        Assert.Equal(1, Count("Changes"));
    }

    [Fact]
    public async Task AnItemTheOwnerCompletedHere_GetsNoSecondCompletion()
    {
        Assert.Equal(
            0,
            (await RunAsync(Token, null, "todoist", "--apply")).Exit);
        await using (var db = Context())
        {
            db.Source = "web";
            var stamps = await db.Items.SingleAsync(
                i => i.Title == "Buy stamps");
            stamps.Complete(
                new DateTimeOffset(2031, 2, 28, 15, 0, 0, TimeSpan.Zero),
                TimeZoneInfo.Utc);
            await db.SaveChangesAsync();
        }

        // Done in Todoist hours before: the same completion, made
        // twice by the owner.
        _todoist.Snapshot = _todoist.Snapshot with
        {
            Items = [.. _todoist.Snapshot.Items.Where(t => t.Id != "1000")],
        };
        _todoist.Fates["1000"] = new TodoistFate(
            TodoistTaskFate.Completed,
            new DateTimeOffset(2031, 2, 28, 9, 0, 0, TimeSpan.Zero));
        _todoist.Events =
        [
            LogEvent("completed", "1000", "2031-02-28T09:00:00Z",
                "Buy stamps"),
        ];

        var (exit, _, error) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply");

        Assert.True(exit == 0, error);
        var (_, done) = await ItemAsync("Buy stamps");
        Assert.Equal(
            new DateTimeOffset(2031, 2, 28, 15, 0, 0, TimeSpan.Zero),
            Assert.Single(done).CompletedAt);
    }

    [Fact]
    public async Task ATaskReopenedAfterAFinishedItem_IsNotRecordedAgain()
    {
        _todoist.Events =
        [
            LogEvent("completed", "1999", "2031-02-10T18:00:00Z",
                "Mail the parcel"),
        ];
        Assert.Equal(
            0,
            (await RunAsync(Token, null, "todoist", "--apply")).Exit);

        // Open again in Todoist, now repeating: the state import makes
        // it an item of its own.
        _todoist.Snapshot = _todoist.Snapshot with
        {
            Items =
            [
                .. _todoist.Snapshot.Items,
                new TodoistTask
                {
                    Id = "1999",
                    Content = "Mail the parcel",
                    ProjectId = "200",
                    Due = new TodoistDue
                    {
                        Date = "2031-03-05",
                        String = "every day",
                        Lang = "en",
                        IsRecurring = true,
                    },
                },
            ],
        };

        var (exit, output, error) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply");

        Assert.True(exit == 0, error);
        Assert.Contains(
            "completions unchanged\titem\t1999\tMail the parcel",
            output);
        Assert.Equal(1, Count("Completions"));
        Assert.Contains("already there 1;", error);
    }

    [Fact]
    public async Task UndoingARun_TakesTheCompletionsBackToo()
    {
        _todoist.Events =
        [
            LogEvent("completed", "1001", "2031-02-20T13:00:00Z",
                "Water plants", repeating: true),
            LogEvent("completed", "1999", "2031-02-10T18:00:00Z",
                "Mail the parcel"),
        ];
        var (exit, _, error) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply");
        Assert.True(exit == 0, error);
        Assert.Equal(2, Count("Completions"));
        var change = long.Parse(
            System.Text.RegularExpressions.Regex
                .Match(error, @"Imported as change (\d+)")
                .Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);

        await using (var db = Context())
        {
            db.Source = "web";
            await db.UndoAsync(change);
        }

        Assert.Equal(0, Count("Completions"));
        Assert.Equal(0, Count("TodoistLinks"));
        using var connection = new SqliteConnection(
            $"Data Source={_path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM \"Items\" WHERE \"DeletedAt\" IS NULL";
        Assert.Equal(0L, (long)command.ExecuteScalar()!);
    }

    [Fact]
    public async Task WhenTheLogCannotBeRead_TheRestIsImported()
    {
        _todoist.Events = null;

        var (exit, _, error) = await RunAsync(
            Token,
            null,
            "todoist",
            "--apply");

        Assert.Equal(0, exit);
        Assert.Contains("Could not read the completions", error);
        Assert.Contains("Imported as change", error);
        Assert.Equal(6, Count("Items"));
    }

    private sealed class FailingTodoist : ITodoistSource
    {
        public Task<TodoistSnapshot> SnapshotAsync(
            CancellationToken cancellationToken)
        {
            throw new TodoistException("Todoist did not accept the token.");
        }

        public Task<IReadOnlyDictionary<string, TodoistFate>> FatesAsync(
            IReadOnlyCollection<string> taskIds,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<TodoistActivity>?> CompletionEventsAsync(
            DateTimeOffset since,
            DateTimeOffset until,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<TodoistActivity>?>(null);
        }
    }

    private sealed class Production : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";

        public string ApplicationName { get; set; } = "Nudge.Web";

        public string ContentRootPath { get; set; } = "";

        public IFileProvider ContentRootFileProvider { get; set; } =
            new NullFileProvider();
    }
}
