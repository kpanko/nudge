using Microsoft.AspNetCore.Components;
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
/// page, until the first write here. One write at a time: a click while one is running is
/// ignored, so a double click cannot send two.
/// </summary>
public abstract class InPlaceView : ComponentBase
{
    [Inject]
    private IServiceScopeFactory Scopes { get; set; } = default!;

    [Inject]
    protected WebWrites Writes { get; set; } = default!;

    /// <summary>The change the Undo bar offers to take back.
    /// </summary>
    protected Change? Notice { get; private set; }

    /// <summary>A write is running.</summary>
    protected bool Busy { get; private set; }

    /// <summary>Whether the controls work yet: not until the circuit
    /// is up, as the page is first sent rendered on the server.
    /// </summary>
    protected bool Ready => RendererInfo.IsInteractive && !Busy;

    protected override Task OnInitializedAsync()
    {
        return ReadAsync(LoadAsync);
    }

    /// <summary>Reads what the list shows.</summary>
    protected abstract Task LoadAsync(UiQueries queries);

    /// <summary>
    /// Carries out one write, unless one is running. After a change,
    /// the list is read again and the Undo bar shows the change.
    /// </summary>
    /// <returns>The result, or null if another write was running.
    /// </returns>
    protected async Task<WebWriteResult?> WriteAsync(
        Func<Task<WebWriteResult>> write)
    {
        if (Busy)
        {
            return null;
        }

        // Drawn here as well as by the component whose event it was:
        // a row's button is the row's, and the list must redraw.
        Busy = true;
        StateHasChanged();
        try
        {
            var result = await write();
            if (result.Error is null)
            {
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

            return result;
        }
        finally
        {
            Busy = false;
            StateHasChanged();
        }
    }

    /// <summary>Takes back the change in the Undo bar.</summary>
    protected Task<WebWriteResult?> UndoAsync(string key)
    {
        var change = Notice!.Id;
        return WriteAsync(() => Writes.UndoAsync(key, change));
    }

    private async Task ReadAsync(Func<UiQueries, Task> read)
    {
        await using var scope = Scopes.CreateAsyncScope();
        await read(scope.ServiceProvider.GetRequiredService<UiQueries>());
    }
}
