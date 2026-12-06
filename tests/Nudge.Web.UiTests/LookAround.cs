using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nudge.Web.Auth;
using Nudge.Web.Data;
using Nudge.Web.Tests;

namespace Nudge.Web.UiTests;

/// <summary>
/// The look-around host, for the owner and for agents doing UX
/// walkthroughs: <c>dotnet run --project tests/Nudge.Web.UiTests</c>
/// starts the browser tests' host (<see cref="BrowserHost"/>) on a
/// database of its own, has the verify skill's seed fill it through
/// the API, prints the address and stays up until stopped. Signing
/// in goes through the fake Google, as the owner. Everything in it is
/// invented, and it never touches the live app or its database.
/// <c>dotnet test</c> does not run this: the test host loads the
/// assembly as a library.
/// </summary>
internal static class LookAround
{
    /// <summary>Overrides where Git Bash is (Windows) or which bash
    /// to run.</summary>
    public const string BashVariable = "NUDGE_BASH";

    private const string StopFile = "stop";

    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 0)
        {
            await Console.Error.WriteLineAsync(
                "Usage: dotnet run --project tests/Nudge.Web.UiTests");
            return 2;
        }

        // As under dotnet test: the test factory finds the app's
        // content root from MvcTestingAppManifest.json in the current
        // folder, and dotnet run starts in the caller's.
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        var repository = Repository();
        var bash = Bash();
        if (repository is null || bash is null)
        {
            await Console.Error.WriteLineAsync(
                repository is null
                    ? "look: run this from the repository's build output."
                    : "look: no bash found. Install Git for Windows, or"
                        + $" set {BashVariable} to Git Bash's bash.exe.");
            return 1;
        }

        // From the start, so that Ctrl+C while seeding still cleans
        // up. Removed before the source is disposed: a second Ctrl+C
        // while stopping must not find it gone.
        using var stopped = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            Stop(stopped);
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            using var terminate = PosixSignalRegistration.Create(
                PosixSignal.SIGTERM,
                signal =>
                {
                    signal.Cancel = true;
                    Stop(stopped);
                });
            return await RunAsync(repository, bash, stopped.Token);
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    private static void Stop(CancellationTokenSource stopped)
    {
        try
        {
            stopped.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already stopping.
        }
    }

    private static async Task<int> RunAsync(
        string repository,
        string bash,
        CancellationToken stopped)
    {
        var folder = Path.Combine(
            Path.GetTempPath(),
            $"nudge-look-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(folder, "scratch"));
        var zone = OwnerZone();
        var database = Path.Combine(folder, "scratch", "nudge.db");
        var keep = false;
        DropInheritedDatabase();
        try
        {
            await using var host = await BrowserHost.StartEmptyAsync(
                new BrowserHost.LookSettings(database, zone));
            if (!UsesDatabase(host, database))
            {
                await Console.Error.WriteLineAsync(
                    "look: the host is not on its own database; stopping.");
                return 1;
            }

            Console.WriteLine($"look: seeding the host ({zone})");
            var seeded = await SeedAsync(
                host,
                repository,
                bash,
                folder,
                zone,
                stopped);
            if (seeded is null)
            {
                Console.WriteLine("look: stopped while seeding");
                return 1;
            }

            if (seeded != 0)
            {
                keep = true;
                await Console.Error.WriteLineAsync(
                    "look: the seed failed; stopping. Its folder, with"
                    + " what it sent and got back if it got that far, is"
                    + " kept: "
                    + folder);
                return 1;
            }

            Console.WriteLine(
                $"""

                Nudge, on invented data only, is at:

                    {host.BaseAddress}/

                It signs you in as {BrowserHost.OwnerEmail} through a
                fake Google. The data is listed in
                .claude/skills/verify/seed-data.md.

                To stop: press Ctrl+C, or create the file
                    {Path.Combine(folder, StopFile)}
                """);
            await UntilStoppedAsync(Path.Combine(folder, StopFile), stopped);
            Console.WriteLine("look: stopping");
            return 0;
        }
        finally
        {
            // After the host, which deletes its database, is gone.
            if (!keep)
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception e) when (
                    e is IOException or UnauthorizedAccessException)
                {
                    // Still in use; the temporary folder gets cleaned.
                }
            }
        }
    }

    /// <summary>Runs look.sh, which runs the verify skill's seed
    /// against the host through its API, with a token made for it.
    /// </summary>
    /// <returns>Its exit code, or null if stopped first.</returns>
    private static async Task<int?> SeedAsync(
        BrowserHost host,
        string repository,
        string bash,
        string folder,
        string zone,
        CancellationToken stopped)
    {
        const string tokenName = "look-around";
        string token;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<NudgeDbContext>();
            (token, _) = await ApiTokens.CreateAsync(
                db,
                tokenName,
                DateTimeOffset.UtcNow);
        }

        var start = new ProcessStartInfo(bash)
        {
            UseShellExecute = false,
            WorkingDirectory = repository,
        };
        // Forward slashes: bash reads a backslash as an escape.
        start.ArgumentList.Add(
            Path.Combine(repository, ".claude", "skills", "verify", "look.sh")
                .Replace('\\', '/'));
        // By environment, never on a command line.
        start.Environment["NUDGE_LOOK_BASE"] = host.BaseAddress;
        start.Environment["NUDGE_LOOK_DIR"] = folder;
        start.Environment["NUDGE_LOOK_TIME_ZONE"] = zone;
        start.Environment["NUDGE_LOOK_TOKEN_NAME"] = tokenName;
        start.Environment["NUDGE_LOOK_TOKEN"] = token;
        Process? started;
        try
        {
            started = Process.Start(start);
        }
        catch (Win32Exception e)
        {
            await Console.Error.WriteLineAsync(
                $"look: could not start {bash}: {e.Message}");
            started = null;
        }

        if (started is null)
        {
            return 127;
        }

        using var seed = started;
        try
        {
            await seed.WaitForExitAsync(stopped);
            return seed.ExitCode;
        }
        catch (OperationCanceledException)
        {
            seed.Kill(entireProcessTree: true);
            await seed.WaitForExitAsync();
            return null;
        }
    }

    /// <summary>
    /// Takes any <c>ConnectionStrings</c> setting out of this
    /// process's environment before the host starts. The test
    /// factory's own setting wins over it today, but the host
    /// migrates the database it opens at once, before any check.
    /// </summary>
    private static void DropInheritedDatabase()
    {
        foreach (DictionaryEntry entry in
            Environment.GetEnvironmentVariables())
        {
            var name = (string)entry.Key;
            if (name.StartsWith(
                    "ConnectionStrings",
                    StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }
    }

    /// <summary>Whether the running host's database is the file it
    /// was given.</summary>
    private static bool UsesDatabase(BrowserHost host, string database)
    {
        using var scope = host.Services.CreateScope();
        var used = scope.ServiceProvider
            .GetRequiredService<NudgeDbContext>()
            .Database
            .GetDbConnection()
            .DataSource;
        return string.Equals(
            Path.GetFullPath(used),
            Path.GetFullPath(database),
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Until Ctrl+C, a termination signal or the stop file.
    /// </summary>
    private static async Task UntilStoppedAsync(
        string stopFile,
        CancellationToken stopped)
    {
        while (!stopped.IsCancellationRequested && !File.Exists(stopFile))
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), stopped);
            }
            catch (OperationCanceledException)
            {
                // Stopped.
            }
        }
    }

    /// <summary>The machine's own zone, so that the host's today is
    /// the owner's; the tests' zone if it has no IANA name.</summary>
    private static string OwnerZone()
    {
        var local = TimeZoneInfo.Local;
        if (local.HasIanaId)
        {
            return local.Id;
        }

        return TimeZoneInfo.TryConvertWindowsIdToIanaId(
            local.Id,
            out var iana)
            ? iana
            : NudgeWebFactory.TimeZone;
    }

    /// <summary>The repository the build output is in: the folder
    /// above it that holds the verify skill.</summary>
    private static string? Repository()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory);
            folder is not null;
            folder = folder.Parent)
        {
            var look = Path.Combine(
                folder.FullName,
                ".claude",
                "skills",
                "verify",
                "look.sh");
            if (File.Exists(look))
            {
                return folder.FullName;
            }
        }

        return null;
    }

    /// <summary>
    /// The bash to run the seed in: <see cref="BashVariable"/> if
    /// set; on Windows, Git Bash, never the bash.exe that starts WSL;
    /// elsewhere, bash from the path.
    /// </summary>
    private static string? Bash()
    {
        if (Environment.GetEnvironmentVariable(BashVariable) is
            { Length: > 0 } chosen)
        {
            return chosen;
        }

        if (!OperatingSystem.IsWindows())
        {
            return "bash";
        }

        var candidates = new List<string>();
        foreach (var root in new[]
        {
            Environment.GetFolderPath(
                Environment.SpecialFolder.ProgramFiles),
            Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "Programs"),
        })
        {
            candidates.Add(Path.Combine(root, "Git", "bin", "bash.exe"));
        }

        // Git installed elsewhere: bin\bash.exe beside its cmd folder.
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var entry in path.Split(
            Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries))
        {
            if (File.Exists(Path.Combine(entry, "git.exe")))
            {
                candidates.Add(Path.Combine(entry, "..", "bin", "bash.exe"));
            }
        }

        return candidates.FirstOrDefault(File.Exists);
    }
}
