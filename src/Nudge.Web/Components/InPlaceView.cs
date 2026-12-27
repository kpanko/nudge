using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Nudge.Web.Api;
using Nudge.Web.Data;

namespace Nudge.Web.Components;

/// <summary>
/// A list that updates in place (an interactive part of a page, run
/// in a circuit): it reads what it shows in a scope of its own each
/// time, so the circuit holds no database context between reads,
/// writes through <see cref="WebWrites"/> (which opens its own scope
/// too), and after a write reads again and shows the change in its
/// Undo bar. A change the page was opened with (<c>?change=</c>, from
/// a write on a static page) is the layout's notice, as on every
/// page, until the first write here.
/// </summary>
/// <remarks>
/// One write at a time: a click while one runs is ignored. After a
/// write, refused or not, from when the list is drawn again, the
/// buttons wait <see cref="HoldMilliseconds"/> before they
/// take another click, because the list has moved under the pointer
/// (the next row up into the place of a completed one, the Undo bar's
/// own Undo in place of the last, a repeating item on its next
/// occurrence): the second click of a double click would land on
/// that. The capture does not wait, so that one item can be typed
/// after another. Nor do the rows' complete buttons, so that several
/// can be clicked one after another: each click takes its turn
/// (<see cref="CompleteInTurnAsync"/>), and LiveRow.razor.js tells
/// a double click from a click on another row.
/// <para>
/// A change made anywhere else (a phone, another tab, an agent) is
/// shown too: <see cref="ChangeFeed"/> says there was one, and the
/// list is read again as soon as the owner is not in the middle of
/// something there (<see cref="CatchUpAsync"/> and live.js). That holds
/// no buttons and leaves the Undo bar as it is.
/// </para>
/// </remarks>
public abstract class InPlaceView : ComponentBase, IDisposable
{
    /// <summary>How long the buttons wait after a write.</summary>
    public const int HoldMilliseconds = 1000;

    /// <summary>How many holds are still running. Counted, rather
    /// than compared with the time: the delay and the clock can
    /// disagree by some milliseconds (on Windows), and a hold found
    /// not quite over when its delay ends would leave the buttons
    /// disabled, as nothing draws them again.</summary>
    private int _holds;

    /// <summary>Done when no write of the list's own is running.
    /// </summary>
    private TaskCompletionSource _idle = Done();

    /// <summary>How long to wait after a change before reading: the
    /// list's own write reads by itself meanwhile, and several changes
    /// made together, as when a phone sends its queue, are read once.
    /// </summary>
    private static readonly TimeSpan Gather =
        TimeSpan.FromMilliseconds(200);

    /// <summary>How long the browser waits for a quiet moment before
    /// it answers that there was none, and is asked again.</summary>
    private const int RestMilliseconds = 10_000;

    /// <summary>How long to wait for that answer: one asked for while
    /// the connection is down never comes.</summary>
    private static readonly TimeSpan AnswerWithin =
        TimeSpan.FromMilliseconds(RestMilliseconds + 5_000);

    /// <summary>How long to wait after a failed read before trying
    /// again.</summary>
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _gone = new();

    /// <summary>There was a change since the list was last read. Set
    /// on the thread that made it.</summary>
    private volatile bool _behind;

    /// <summary><see cref="CatchUpAsync"/> is running.</summary>
    private bool _catchingUp;

    private static TaskCompletionSource Done()
    {
        var done = new TaskCompletionSource();
        done.SetResult();
        return done;
    }

    [Inject]
    private IServiceScopeFactory Scopes { get; set; } = default!;

    [Inject]
    private ILogger<InPlaceView> Logger { get; set; } = default!;

    [Inject]
    private ChangeFeed Feed { get; set; } = default!;

    [Inject]
    private IJSRuntime Browser { get; set; } = default!;

    [Inject]
    protected WebWrites Writes { get; set; } = default!;

    /// <summary>The change the Undo bar offers to take back.
    /// </summary>
    protected Change? Notice { get; private set; }

    /// <summary>The list has been read. Until then it shows nothing:
    /// the page is first sent rendered on the server, and drawn again,
    /// from nothing, once the circuit is up.</summary>
    protected bool Loaded { get; private set; }

    /// <summary>The circuit is up and the list read: the page now
    /// works in place. Each list then renders a hidden marker,
    /// <c>data-live</c>, that the browser tests wait for.</summary>
    protected bool Connected => RendererInfo.IsInteractive && Loaded;

    /// <summary>A write is running.</summary>
    protected bool Busy { get; private set; }

    /// <summary>Whether the capture works: the circuit is up, the
    /// list read, and no write running.</summary>
    protected bool Live =>
        RendererInfo.IsInteractive && Loaded && !Busy;

    /// <summary>Whether the buttons work: as <see cref="Live"/>, and
    /// not just after a write.</summary>
    protected bool Ready =>
        Live && _holds == 0;

    protected override async Task OnInitializedAsync()
    {
        if (RendererInfo.IsInteractive)
        {
            // Before the read, so that no change falls between them.
            Feed.Changed += OnChanged;
        }

        await ReadAsync(LoadAsync);
        Loaded = true;
    }

    /// <summary>Stops listening for changes.</summary>
    public virtual void Dispose()
    {
        Feed.Changed -= OnChanged;
        // Cancelled, not disposed: a wait still running looks at it
        // once more.
        _gone.Cancel();
    }

    private void OnChanged()
    {
        _behind = true;
        _ = StartCatchingUpAsync();
    }

    private async Task StartCatchingUpAsync()
    {
        try
        {
            await InvokeAsync(CatchUpAsync);
        }
        catch (Exception e)
            when (e is OperationCanceledException or ObjectDisposedException)
        {
            // The page has gone.
        }
    }

    /// <summary>
    /// Reads the list again after a change made elsewhere: not while a
    /// write of its own runs, and not until the browser says that the
    /// owner is at rest (see live.js). Does nothing if the list has
    /// been read since the change, as after a write of its own.
    /// </summary>
    private async Task CatchUpAsync()
    {
        if (_catchingUp)
        {
            return;
        }

        _catchingUp = true;
        try
        {
            while (_behind)
            {
                await Task.Delay(Gather, _gone.Token);
                await _idle.Task;
                if (!Loaded || !_behind || !await AtRestAsync())
                {
                    continue;
                }

                await _idle.Task;
                if (_behind
                    && !_gone.IsCancellationRequested
                    && !await ReadAgainAsync())
                {
                    await Task.Delay(RetryAfter, _gone.Token);
                }
            }
        }
        finally
        {
            _catchingUp = false;
        }
    }

    /// <summary>Whether the owner is at rest, waiting a while for it.
    /// False also while the connection is down: asked again, it answers
    /// once the browser is back.</summary>
    private async Task<bool> AtRestAsync()
    {
        using var wait = CancellationTokenSource
            .CreateLinkedTokenSource(_gone.Token);
        wait.CancelAfter(AnswerWithin);
        try
        {
            return await Browser.InvokeAsync<bool>(
                "nudgeLive.rest",
                wait.Token,
                RestMilliseconds);
        }
        catch (OperationCanceledException)
            when (!_gone.IsCancellationRequested)
        {
            return false;
        }
        catch (JSDisconnectedException)
        {
            // For good: Blazor is about to dispose of the page.
            await Task.Delay(Timeout.Infinite, _gone.Token);
            return false;
        }
        catch (JSException e)
        {
            // live.js is missing, and with it the check of clicks on
            // rows that move: the list stays as it is meanwhile.
            Logger.LogWarning(e, "The browser could not say if it is at rest.");
            await Task.Delay(RetryAfter, _gone.Token);
            return false;
        }
    }

    /// <summary>Reads what the list shows.</summary>
    protected abstract Task LoadAsync(UiQueries queries);

    /// <summary>Completes an item once no write is running: a click
    /// made while one is waits for it, and is not dropped.</summary>
    protected async Task<WebWriteResult?> CompleteInTurnAsync(
        Func<Task<WebWriteResult>> write)
    {
        while (Busy)
        {
            await _idle.Task;
        }

        return await WriteAsync(write);
    }

    /// <summary>
    /// Carries out one write, unless one is running. Afterwards the
    /// list is read again, refused or not (a refusal may come from a
    /// change made elsewhere), and the Undo bar shows the change. An
    /// error that is not a refusal is shown as one, and logged, rather
    /// than ending the circuit.
    /// </summary>
    /// <returns>The result, or null if the write was not sent.
    /// </returns>
    protected async Task<WebWriteResult?> WriteAsync(
        Func<Task<WebWriteResult>> write)
    {
        if (Busy || !Loaded)
        {
            return null;
        }

        // Drawn here as well as by the component whose event it was:
        // a row's button is the row's, and the list must redraw.
        Busy = true;
        _idle = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        StateHasChanged();
        try
        {
            WebWriteResult result;
            try
            {
                // Off the circuit's thread: the database's work is
                // done synchronously (SQLite), and while it runs the
                // circuit would take none of the page's events, such
                // as typing, which then lands after what the write
                // does to the page and is lost.
                result = await Task.Run(write);
            }
            catch (Exception e)
            {
                Logger.LogError(e, "A write made in place failed.");
                result = WebWriteResult.Invalid(
                    "Something went wrong. See the Changes page for"
                    + " whether it was saved.");
            }

            try
            {
                _behind = false;
                await ReadAsync(
                    async queries =>
                    {
                        if (result.ChangeId is { } id)
                        {
                            Notice = await queries.ChangeAsync(id);
                        }

                        await LoadAsync(queries);
                    });
            }
            catch (Exception e)
            {
                Logger.LogError(e, "The list could not be read again.");
                _behind = true;
                _ = StartCatchingUpAsync();
                return result.Error is null
                    ? result with
                    {
                        Error = "Done, but the list could not be read"
                            + " again. Reload the page.",
                    }
                    : result;
            }

            return result;
        }
        finally
        {
            // From when the list is drawn again, refused or not, since
            // it may have moved either way.
            _holds++;
            _ = ReleaseAsync();
            Busy = false;
            _idle.TrySetResult();
            StateHasChanged();
        }
    }

    /// <summary>Whether the write was carried out: without an error,
    /// or with a change and an error from reading the list again
    /// afterwards. Its key is then used up.</summary>
    protected static bool Carried(WebWriteResult result)
    {
        return result.Error is null || result.ChangeId is not null;
    }

    /// <summary>Takes back the change the Undo bar showed when it
    /// was clicked.</summary>
    protected Task<WebWriteResult?> UndoAsync(
        string key,
        long change)
    {
        return WriteAsync(() => Writes.UndoAsync(key, change));
    }

    /// <summary>
    /// Shows a change made in the item dialog over the list (see
    /// <see cref="InPlace.ItemDialog"/>) in the list's Undo bar, and
    /// reads the list again, so that it is up to date under the
    /// dialog and when it closes. After a write of the list's own that
    /// was still running, so that its older change and read do not
    /// land last. A failed read is logged and tried again; the list
    /// stays as it was meanwhile.
    /// </summary>
    protected async Task ShowChangeAsync(Change? change)
    {
        await _idle.Task;
        if (change is not null)
        {
            Notice = change;
        }

        if (!await ReadAgainAsync())
        {
            _ = StartCatchingUpAsync();
        }
    }

    /// <summary>Reads the list again and draws it. A failed read is
    /// logged; the list stays as it was, and behind.</summary>
    /// <returns>Whether it was read.</returns>
    private async Task<bool> ReadAgainAsync()
    {
        var read = false;
        _behind = false;
        try
        {
            await ReadAsync(LoadAsync);
            read = true;
        }
        catch (Exception e)
        {
            Logger.LogError(e, "The list could not be read again.");
            _behind = true;
        }

        StateHasChanged();
        return read;
    }

    /// <summary>Ends a hold when its time is up and draws the buttons
    /// again, unless the page has gone meanwhile.</summary>
    private async Task ReleaseAsync()
    {
        await Task.Delay(HoldMilliseconds);
        try
        {
            await InvokeAsync(
                () =>
                {
                    _holds--;
                    StateHasChanged();
                });
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Reads in a scope of its own.</summary>
    protected async Task ReadAsync(Func<UiQueries, Task> read)
    {
        await using var scope = Scopes.CreateAsyncScope();
        await read(scope.ServiceProvider.GetRequiredService<UiQueries>());
    }
}
