namespace Nudge.Web.Tests;

/// <summary>A clock that shows the time it is told to.</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    private long _reads;

    public DateTimeOffset Now { get; set; } = now;

    /// <summary>If set, every other reading shows this instead of
    /// <see cref="Now"/>, as if the clock kept crossing a moment.
    /// </summary>
    public DateTimeOffset? Alternate { get; set; }

    public override DateTimeOffset GetUtcNow()
    {
        var second = Interlocked.Increment(ref _reads) % 2 == 0;
        return second && Alternate is { } alternate ? alternate : Now;
    }
}
