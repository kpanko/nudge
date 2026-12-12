namespace Nudge.Web.UiTests;

/// <summary>
/// A browser test run once for each set of data. Like
/// <see cref="PlaywrightFactAttribute"/>, it runs only when
/// <c>NUDGE_PLAYWRIGHT=1</c> and is reported as skipped otherwise.
/// </summary>
public sealed class PlaywrightTheoryAttribute : TheoryAttribute
{
    public PlaywrightTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable(
                PlaywrightFactAttribute.Variable) != "1")
        {
            Skip = $"Set {PlaywrightFactAttribute.Variable}=1 to run the"
                + " browser tests; install Chromium, WebKit and"
                + " Firefox first with the built project's playwright.ps1"
                + " install chromium webkit firefox.";
        }
    }
}
