namespace Nudge.Web.Components;

/// <summary>
/// Says that <see cref="WebWrites"/> carried out a write. Scoped, so
/// a circuit has its own: the parts of a page that update in place
/// share it, and one that shows what a write may change elsewhere on
/// the page (the navigation's counts, see
/// <see cref="Layout.ViewsNav"/>) reads again when it fires. In a
/// request (a posted form) nothing listens: the page that follows is
/// read afresh.
/// </summary>
public sealed class WriteSignal
{
    /// <summary>Raised after each write carried out, on the thread
    /// the write ran on, which may not be the circuit's.</summary>
    public event Action? Written;

    public void Raise()
    {
        Written?.Invoke();
    }
}
