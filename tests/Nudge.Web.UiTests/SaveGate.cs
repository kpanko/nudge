using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Nudge.Web.UiTests;

/// <summary>
/// Holds the app's next save until the test lets it go, so that a
/// test can act while a write is still waiting, rather than hoping
/// it is quick enough. Added to the app's database context by
/// <see cref="BrowserHost"/>; until <see cref="Hold"/> is called it
/// lets every save through.
/// </summary>
internal sealed class SaveGate : SaveChangesInterceptor
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly object _lock = new();
    private bool _armed;
    private TaskCompletionSource _reached = New();
    private TaskCompletionSource _released = New();

    /// <summary>Holds the next save, once.</summary>
    public void Hold()
    {
        lock (_lock)
        {
            _armed = true;
            _reached = New();
            _released = New();
        }
    }

    /// <summary>Waits until the held save has started.</summary>
    public Task ReachedAsync()
    {
        lock (_lock)
        {
            return _reached.Task.WaitAsync(Patience);
        }
    }

    /// <summary>Lets the held save go on. Safe to call more than
    /// once, or with nothing held.</summary>
    public void Release()
    {
        lock (_lock)
        {
            _armed = false;
            _released.TrySetResult();
        }
    }

    public override async ValueTask<InterceptionResult<int>>
        SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
    {
        if (Take() is { } released)
        {
            await released.WaitAsync(Patience, cancellationToken);
        }

        return result;
    }

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        Take()?.Wait(Patience);
        return result;
    }

    /// <summary>The save to wait for, if this one is to be held.
    /// </summary>
    private Task? Take()
    {
        lock (_lock)
        {
            if (!_armed)
            {
                return null;
            }

            _armed = false;
            _reached.TrySetResult();
            return _released.Task;
        }
    }

    private static TaskCompletionSource New()
    {
        return new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
