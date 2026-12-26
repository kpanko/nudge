namespace Nudge.Web.Push;

/// <summary>
/// Asks for a "sync" push for something the change log does not
/// have: a reminder answered on the web, which is bookkeeping, not a
/// change to the owner's data. <see cref="PushService"/> looks at it
/// each round; with push off, nothing does.
/// </summary>
public sealed class PushSignal
{
    private int _asked;

    public void Ask()
    {
        Interlocked.Exchange(ref _asked, 1);
    }

    /// <summary>Whether a push was asked for since the last call.
    /// </summary>
    public bool Take()
    {
        return Interlocked.Exchange(ref _asked, 0) == 1;
    }
}
