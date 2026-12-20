using Nudge.Web.Data;

namespace Nudge.Web.Components;

/// <summary>
/// The delivery log in one line, for the soak: how many reminders
/// the phone showed on time, late, or not at all. A reminder counts
/// as on time when the phone showed it within <see cref="Grace"/>
/// of its fire time. One that came due less than
/// <see cref="Settle"/> ago and is not shown yet is left to settle,
/// since the phone may not have reported it.
/// </summary>
public sealed record DeliverySummary(
    int OnTime,
    int Late,
    int NotShown,
    int Settling)
{
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(2);

    public static readonly TimeSpan Settle = TimeSpan.FromMinutes(10);

    public int Total => OnTime + Late + NotShown + Settling;

    /// <summary>Whether every reminder that came due was shown on
    /// time.</summary>
    public bool AllOnTime => Late == 0 && NotShown == 0;

    public static DeliverySummary Of(
        IEnumerable<LoggedFiring> firings,
        DateTimeOffset now)
    {
        int onTime = 0, late = 0, notShown = 0, settling = 0;
        foreach (var firing in firings)
        {
            var shown = firing.Entries
                .Where(e => e.Kind == DeliveryKind.Shown)
                .Select(e => (DateTimeOffset?)e.At)
                .Min();
            if (shown is { } at)
            {
                if (at - firing.FireAt <= Grace)
                {
                    onTime++;
                }
                else
                {
                    late++;
                }
            }
            else if (now - firing.FireAt < Settle)
            {
                settling++;
            }
            else
            {
                notShown++;
            }
        }

        return new DeliverySummary(onTime, late, notShown, settling);
    }
}
