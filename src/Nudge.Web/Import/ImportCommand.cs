using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Nudge.Web.Data;

namespace Nudge.Web.Import;

/// <summary>
/// The <c>import</c> command line, run as
/// <c>dotnet Nudge.Web.dll import todoist ...</c> on the server (over
/// <c>fly ssh console</c>). It reads the owner's Todoist account and
/// writes what it finds into the database as one change, which can
/// be undone. Without <c>--apply</c> it is a dry run: it does the
/// whole import, prints the report, and keeps nothing.
/// </summary>
public static class ImportCommand
{
    public const string Name = "import";

    /// <summary>Where the Todoist token is read from first.</summary>
    public const string TokenVariable = "TODOIST_API_TOKEN";

    /// <summary>Recorded as who made the change.</summary>
    public const string Source = "import:todoist";

    public const int UsageError = 2;

    public const int Refused = 1;

    /// <summary>The form that reads an export's history.</summary>
    public const string History = "todoist-history";

    /// <summary>
    /// From when <c>import todoist</c> reads completions from the
    /// account's activity log: a day before the owner's export was
    /// made (16 Nov 2026), so nothing falls between the two. A
    /// completion both hold is the same one, recorded once.
    /// </summary>
    public static readonly DateTimeOffset CompletionsSince =
        new(2026, 11, 15, 0, 0, 0, TimeSpan.Zero);

    private const string Usage =
        """
        Usage:
          import todoist [--apply] [--waiting-for NAME]... [--someday NAME]...

        Reads the Todoist account whose API token is in TODOIST_API_TOKEN
        (or is typed when asked) and imports its projects, sections,
        labels and open tasks, and the completions in its activity log
        since 15 Nov 2026. Without --apply nothing is kept.
          --waiting-for NAME  Open tasks in the Todoist project or
                              section NAME, or with the label NAME
                              (in the inbox too), go on Waiting for.
                              May be given more than once.
          --someday NAME      The same, for Someday.
        Give the same --waiting-for and --someday names every time: an
        item no longer named is moved back to Next actions, unless it
        was moved by hand in Nudge.
          import todoist-history ZIP [--apply]

        Reads the completions in a Todoist export (the zip Todoist
        emails) into the completion history, on the items the first
        form imported; a task no longer in Todoist gets a finished
        item. Run the first form with --apply before this one. Running
        it again adds nothing. Delete the zip afterwards.

        The report (titles included) goes to standard output; save it
        somewhere private. Everything else goes to standard error.
        """;

    /// <summary>Run from <c>Program</c>, with the arguments after
    /// <c>import</c>.</summary>
    public static async Task<int> MainAsync(string[] args)
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { Args = [] });
        using var http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        return await RunAsync(
            args,
            builder.Configuration,
            builder.Environment,
            Console.Out,
            Console.Error,
            TimeProvider.System,
            token => new TodoistClient(http, token),
            ReadToken);
    }

    /// <summary>
    /// Opens the database the configuration names and runs the
    /// import. Like the <c>token</c> command, it never creates or
    /// migrates a database.
    /// </summary>
    /// <param name="sourceFor">Makes the Todoist source from the
    /// token.</param>
    /// <param name="readToken">Asks for the token when the
    /// environment variable is not set; null if none was given.
    /// </param>
    /// <returns>0, <see cref="Refused"/> or
    /// <see cref="UsageError"/>.</returns>
    public static async Task<int> RunAsync(
        string[] args,
        IConfiguration configuration,
        IHostEnvironment environment,
        TextWriter output,
        TextWriter error,
        TimeProvider clock,
        Func<string, ITodoistSource> sourceFor,
        Func<string?> readToken,
        CancellationToken cancellationToken = default)
    {
        if (args is [History, .. var history])
        {
            return await RunHistoryAsync(
                history,
                configuration,
                environment,
                output,
                error,
                clock,
                cancellationToken);
        }

        if (Parse(args) is not { } request)
        {
            await error.WriteLineAsync(Usage);
            return UsageError;
        }

        OwnerTimeZone zone;
        try
        {
            zone = OwnerTimeZone.From(configuration, environment);
        }
        catch (InvalidOperationException e)
        {
            await error.WriteLineAsync(e.Message);
            return Refused;
        }

        var connection = new SqliteConnectionStringBuilder(
            DatabaseSetup.ConnectionString(configuration))
        {
            Mode = SqliteOpenMode.ReadWrite,
        };
        var file = Path.GetFullPath(connection.DataSource);
        await error.WriteLineAsync($"Database: {file}");
        if (!File.Exists(file))
        {
            await error.WriteLineAsync(
                $"There is no database at {file}. Set"
                + " ConnectionStrings__Nudge to the app's database."
                + " Nothing was created.");
            return Refused;
        }

        var token = configuration[TokenVariable];
        if (string.IsNullOrWhiteSpace(token))
        {
            token = readToken();
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            await error.WriteLineAsync(
                $"No Todoist API token. Set {TokenVariable}, or type it"
                + " when asked. It is in Todoist's Settings,"
                + " Integrations, Developer.");
            return Refused;
        }

        var source = sourceFor(token);

        // Read before the open tasks: a completion made in between is
        // then of a task the snapshot already shows finished, which
        // the state import completes; the next run finds it there.
        var events = await source.CompletionEventsAsync(
            CompletionsSince,
            clock.GetUtcNow().AddMinutes(1),
            cancellationToken);
        TodoistSnapshot snapshot;
        try
        {
            snapshot = await source.SnapshotAsync(cancellationToken);
        }
        catch (Exception e) when (
            e is TodoistException or HttpRequestException
                or TaskCanceledException)
        {
            await error.WriteLineAsync(
                "Could not read Todoist: " + e.Message);
            return Refused;
        }

        var options = new DbContextOptionsBuilder<NudgeDbContext>()
            .UseSqlite(connection.ConnectionString)
            .Options;
        await using var db = new NudgeDbContext(options, clock)
        {
            Source = Source,
            Description = "Import from Todoist",
        };
        if ((await db.Database.GetPendingMigrationsAsync(cancellationToken))
            .Any())
        {
            await error.WriteLineAsync(
                "The database is not up to date. Start the app, or"
                + " wait for it to finish starting, and try again."
                + " Nothing was changed.");
            return Refused;
        }

        // Asked before the transaction: Todoist may be slow, and the
        // app cannot write while the import holds the database.
        var gone = await TodoistImport.GoneTasksAsync(
            db,
            snapshot,
            cancellationToken);
        var fates = await source.FatesAsync(
            gone.Keys,
            clock.GetUtcNow(),
            cancellationToken);

        var import = new TodoistImport(
            db,
            new TodoistImportOptions(
                zone.Zone,
                clock.GetUtcNow(),
                request.WaitingFor,
                request.Someday));

        // After the state import, in the same change: a task it
        // completes then has the completion it made.
        var recent = new TodoistHistory(
            db,
            new TodoistHistoryOptions(
                zone.Zone,
                snapshot.Items
                    .Where(task => task is
                    {
                        Checked: false,
                        IsDeleted: false,
                        Due.IsRecurring: true,
                    })
                    .Select(task => task.Id)
                    .ToHashSet()));

        // Taken before anything is read, as every write in the app
        // does: SQLite's write lock, so nothing changes underneath.
        long? changeId = null;
        await using (var transaction = await db.Database
                         .BeginTransactionAsync(cancellationToken))
        {
            await import.RunAsync(snapshot, gone, fates, cancellationToken);
            if (events is not null)
            {
                await recent.RunAsync(
                    new TodoistExport { Activities = [.. events] },
                    cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);

            // Released before anything is written out: a reader of the
            // output that stops reading must not keep the app from
            // writing.
            if (request.Apply)
            {
                await transaction.CommitAsync(cancellationToken);
                changeId = db.LastChange?.Id;
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
            }
        }

        await output.WriteLineAsync("result\twhat\ttodoist id\tname\tdetail");
        foreach (var line in import.Report)
        {
            await WriteAsync(output, line);
        }

        foreach (var line in recent.Report)
        {
            await WriteAsync(
                output,
                line with { Kind = "completions " + line.Kind });
        }

        var counts = import.Report
            .GroupBy(line => (line.Kind, line.What))
            .OrderBy(group => group.Key.Kind, StringComparer.Ordinal)
            .ThenBy(group => group.Key.What, StringComparer.Ordinal)
            .Select(group =>
                $"{group.Key.Kind} {group.Key.What}: {group.Count()}");
        foreach (var count in counts)
        {
            await error.WriteLineAsync(count);
        }

        if (events is null)
        {
            await error.WriteLineAsync(
                "Could not read the completions in Todoist's activity"
                + " log; none were brought in. The rest of the import"
                + " is not affected. Run it again later for them.");
        }
        else
        {
            var done = recent.Counts;
            await error.WriteLineAsync(
                "Completions since "
                + CompletionsSince.ToString(
                    "d MMM yyyy",
                    System.Globalization.CultureInfo.InvariantCulture)
                + ":"
                + $" events {done.Events}; taken back {done.Undone};"
                + $" repeats within a minute {done.Collapsed}; recorded"
                + $" {done.Recorded}; already there {done.AlreadyThere};"
                + $" of finished tasks {done.OfFinishedTasks}; finished"
                + $" items made {done.ItemsCreated}.");
        }

        if (!request.Apply)
        {
            await error.WriteLineAsync(
                "Dry run: nothing was kept. Run again with --apply to"
                + " import.");
            return 0;
        }

        await error.WriteLineAsync(
            changeId is { } change
                ? $"Imported as change {change}. Undo it with"
                    + $" POST /api/changes/{change}/undo."
                : "Nothing to change: Nudge already matches Todoist.");
        return 0;
    }

    /// <summary>
    /// <c>import todoist-history ZIP [--apply]</c>: the export's
    /// completions, as one change, after the state import.
    /// </summary>
    private static async Task<int> RunHistoryAsync(
        string[] args,
        IConfiguration configuration,
        IHostEnvironment environment,
        TextWriter output,
        TextWriter error,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var apply = args.Count(arg => arg == "--apply") == 1;
        var rest = args.Where(arg => arg != "--apply").ToList();
        if (args.Length != rest.Count + (apply ? 1 : 0)
            || rest is not [var path]
            || path.StartsWith("--", StringComparison.Ordinal))
        {
            await error.WriteLineAsync(Usage);
            return UsageError;
        }

        OwnerTimeZone zone;
        try
        {
            zone = OwnerTimeZone.From(configuration, environment);
        }
        catch (InvalidOperationException e)
        {
            await error.WriteLineAsync(e.Message);
            return Refused;
        }

        var connection = new SqliteConnectionStringBuilder(
            DatabaseSetup.ConnectionString(configuration))
        {
            Mode = SqliteOpenMode.ReadWrite,
        };
        var file = Path.GetFullPath(connection.DataSource);
        await error.WriteLineAsync($"Database: {file}");
        if (!File.Exists(file))
        {
            await error.WriteLineAsync(
                $"There is no database at {file}. Set"
                + " ConnectionStrings__Nudge to the app's database."
                + " Nothing was created.");
            return Refused;
        }

        TodoistExport export;
        try
        {
            await using var stream = File.OpenRead(path);
            export = TodoistExport.Read(stream);
        }
        catch (Exception e) when (
            e is IOException or UnauthorizedAccessException
                or InvalidDataException or System.Text.Json.JsonException)
        {
            await error.WriteLineAsync(
                "Could not read the export: " + e.Message);
            return Refused;
        }

        var options = new DbContextOptionsBuilder<NudgeDbContext>()
            .UseSqlite(connection.ConnectionString)
            .Options;
        await using var db = new NudgeDbContext(options, clock)
        {
            Source = Source,
            Description = "Import of Todoist history",
        };
        if ((await db.Database.GetPendingMigrationsAsync(cancellationToken))
            .Any())
        {
            await error.WriteLineAsync(
                "The database is not up to date. Start the app, or"
                + " wait for it to finish starting, and try again."
                + " Nothing was changed.");
            return Refused;
        }

        if (!await TodoistHistory.StateImportedAsync(db, cancellationToken))
        {
            await error.WriteLineAsync(
                "Nothing has been imported from Todoist yet. Run"
                + " 'import todoist --apply' first, so that the"
                + " completions of open tasks have items to go on."
                + " Nothing was changed.");
            return Refused;
        }

        var import = new TodoistHistory(
            db,
            new TodoistHistoryOptions(zone.Zone));
        long? changeId = null;
        await using (var transaction = await db.Database
                         .BeginTransactionAsync(cancellationToken))
        {
            await import.RunAsync(export, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            if (apply)
            {
                await transaction.CommitAsync(cancellationToken);
                changeId = db.LastChange?.Id;
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
            }
        }

        await output.WriteLineAsync("result\twhat\ttodoist id\tname\tdetail");
        foreach (var line in import.Report)
        {
            await WriteAsync(output, line);
        }

        var counts = import.Counts;
        await error.WriteLineAsync(
            $"Completion events: {counts.Events}; taken back:"
            + $" {counts.Undone}; repeats within a minute:"
            + $" {counts.Collapsed}; from completed tasks with no event:"
            + $" {counts.FromTasks}.");
        await error.WriteLineAsync(
            $"Completions recorded: {counts.Recorded}; already there:"
            + $" {counts.AlreadyThere}; finished items made:"
            + $" {counts.ItemsCreated}; report lines skipped:"
            + $" {import.Report.Count(l => l.Kind == "skipped")}.");
        if (!apply)
        {
            await error.WriteLineAsync(
                "Dry run: nothing was kept. Run again with --apply to"
                + " import.");
            return 0;
        }

        await error.WriteLineAsync(
            changeId is { } change
                ? $"Imported as change {change}. Undo it with"
                    + $" POST /api/changes/{change}/undo. Delete the zip."
                : "Nothing to change: the history is already in Nudge.");
        return 0;
    }

    private static Request? Parse(string[] args)
    {
        if (args is not ["todoist", .. var rest])
        {
            return null;
        }

        var apply = false;
        var waiting = new List<string>();
        var someday = new List<string>();
        for (var i = 0; i < rest.Length; i++)
        {
            switch (rest[i])
            {
                case "--apply":
                    apply = true;
                    break;
                case "--waiting-for" when i + 1 < rest.Length:
                    waiting.Add(rest[++i].Trim());
                    break;
                case "--someday" when i + 1 < rest.Length:
                    someday.Add(rest[++i].Trim());
                    break;
                default:
                    return null;
            }
        }

        return new Request(apply, waiting, someday);
    }

    private static Task WriteAsync(
        TextWriter output,
        TodoistReportLine line) =>
        output.WriteLineAsync(string.Join(
            '\t',
            Clean(line.Kind),
            Clean(line.What),
            Clean(line.TodoistId),
            Clean(line.Name),
            Clean(line.Detail)));

    /// <summary>One line, one field: tabs and line breaks in titles
    /// or comments would break the report's columns.</summary>
    private static string Clean(string text) =>
        text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>The token, typed without being shown; or a line of
    /// standard input when that is not a terminal.</summary>
    private static string? ReadToken()
    {
        if (Console.IsInputRedirected)
        {
            return Console.In.ReadLine();
        }

        Console.Error.Write("Todoist API token (not shown): ");
        var token = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                break;
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (token.Length > 0)
                {
                    token.Length--;
                }

                continue;
            }

            token.Append(key.KeyChar);
        }

        Console.Error.WriteLine();
        return token.ToString();
    }

    private sealed record Request(
        bool Apply,
        IReadOnlyCollection<string> WaitingFor,
        IReadOnlyCollection<string> Someday);
}
