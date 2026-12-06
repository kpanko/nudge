using System.Reflection;

namespace Nudge.Web;

/// <summary>
/// Which build of the app is running, so the owner can tell what is
/// deployed. The number is <c>VersionPrefix</c> from
/// Directory.Build.props, whose last part is the CI run that built
/// it (0 for a local build); the commit is the one it was built
/// from, when the build knew it. Both are set at build time: see
/// the Dockerfile and the deploy job.
/// </summary>
public sealed record AppVersion(
    string Number,
    string? Commit)
{
    /// <summary>The running app's own version.</summary>
    public static AppVersion Current { get; } = Parse(
        typeof(AppVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion);

    /// <summary>The commit's first 7 characters, as GitHub shows it.
    /// </summary>
    public string? ShortCommit =>
        Commit is null ? null : Commit[..Math.Min(7, Commit.Length)];

    /// <summary>For the corner of the page: "v0.1.42 · 1a2b3c4".
    /// </summary>
    public string Display =>
        ShortCommit is null ? $"v{Number}" : $"v{Number} · {ShortCommit}";

    /// <summary>Reads an informational version such as
    /// <c>0.1.42+1a2b3c4d...</c>; the part after the plus is the
    /// commit.</summary>
    public static AppVersion Parse(string? informational)
    {
        if (string.IsNullOrWhiteSpace(informational))
        {
            return new AppVersion("0.0.0", null);
        }

        var plus = informational.IndexOf('+');
        if (plus < 0)
        {
            return new AppVersion(informational, null);
        }

        var commit = informational[(plus + 1)..];
        return new AppVersion(
            informational[..plus],
            commit.Length == 0 ? null : commit);
    }
}
