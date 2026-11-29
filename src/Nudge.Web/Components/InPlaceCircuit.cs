using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Nudge.Web.Components;

/// <summary>
/// Whether the scope it is in is an interactive circuit, the one
/// behind a page of the web UI that updates in place, rather than a
/// request. Scoped, so a circuit has its own; Blazor tells it when
/// the circuit opens, before any of the page's events can reach a
/// write. <see cref="WebWrites"/> reads it to know where a write
/// comes from.
/// </summary>
public sealed class InPlaceCircuit : CircuitHandler
{
    public bool Open { get; private set; }

    public override Task OnCircuitOpenedAsync(
        Circuit circuit,
        CancellationToken cancellationToken)
    {
        Open = true;
        return Task.CompletedTask;
    }
}
