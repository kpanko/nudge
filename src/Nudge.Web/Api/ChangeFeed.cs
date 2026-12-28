namespace Nudge.Web.Api;

/// <summary>
/// Says that a change was saved, whoever made it: the web UI, a
/// phone, an agent or an undo. <see cref="WriteRunner"/> raises it,
/// and the pages open in a browser listen (see
/// <see cref="Components.InPlaceView"/>,
/// <see cref="Components.Shared.LiveSignal"/> and
/// <see cref="Components.Layout.ViewsNav"/>) and read again what they
/// show. One for the app and in memory only, which is enough because
/// Nudge runs as one process. A reminder answered or shown is told too:
/// it is not in the change log, but the Notifications page shows it. It carries nothing about the change.
/// </summary>
public sealed class ChangeFeed(ILogger<ChangeFeed> logger)
{
    private long _count;

    /// <summary>How many changes there have been since the app
    /// started, for a page to tell whether it missed one.</summary>
    public long Count => Interlocked.Read(ref _count);

    /// <summary>Raised after a change is committed, on the thread the
    /// write ran on. A listener must only note it and return: the
    /// write's answer waits for it.</summary>
    public event Action? Changed;

    /// <summary>Tells every listener. One that fails is logged and
    /// does not stop the others, nor the write, which is done.
    /// </summary>
    public void Raise()
    {
        Interlocked.Increment(ref _count);
        // The listeners' own work must not run as the request that
        // made the change (its HttpContext travels with the flow).
        using var _ = ExecutionContext.SuppressFlow();
        foreach (var listener in
            Changed?.GetInvocationList().Cast<Action>() ?? [])
        {
            try
            {
                listener();
            }
            catch (Exception e)
            {
                logger.LogError(e, "A page could not be told of a change.");
            }
        }
    }
}
