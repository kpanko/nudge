using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Nudge.Web.Data;

namespace Nudge.Web.Tests.Mcp;

/// <summary>
/// Runs an action once, just before a write of the given description
/// takes its transaction: as another request would, between a tool's
/// first read of an item and its write.
/// </summary>
internal sealed class BeforeWrite : DbTransactionInterceptor
{
    private (string Description, Func<Task> Action)? _next;

    public void Once(
        string description,
        Func<Task> action)
    {
        _next = (description, action);
    }

    public override async ValueTask<InterceptionResult<DbTransaction>>
        TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
    {
        if (_next is { } next
            && eventData.Context is NudgeDbContext db
            && db.Description == next.Description)
        {
            // Cleared first: the action's own write passes here too.
            _next = null;
            await next.Action();
        }

        return result;
    }
}
