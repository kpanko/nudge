namespace Nudge.Web.Data;

/// <summary>
/// Ties something imported from Todoist to the Nudge row it became,
/// so that importing again updates that row instead of making a
/// second one. It also keeps what the import last wrote there, which
/// is how a later import tells an edit made in Nudge (kept) from a
/// value nobody has touched since (brought up to date).
/// </summary>
/// <remarks>
/// Links are the owner's data and go through the change log like any
/// other row, so undoing an import takes its links away with it, and
/// importing again starts afresh.
/// </remarks>
public sealed class TodoistLink
{
    public TodoistLink(
        string kind,
        string todoistId,
        Guid targetId,
        string imported)
    {
        Id = Guid.CreateVersion7();
        Kind = kind;
        TodoistId = todoistId;
        TargetId = targetId;
        Imported = imported;
    }

    public Guid Id { get; private set; }

    /// <summary>What was imported: one of the <c>Kind...</c>
    /// constants of <see cref="Import.TodoistKinds"/>.</summary>
    public string Kind { get; private set; }

    /// <summary>Todoist's id for it, or for a label its name in
    /// lower case.</summary>
    public string TodoistId { get; private set; }

    /// <summary>The id of the Nudge item, project or context.
    /// </summary>
    public Guid TargetId { get; private set; }

    /// <summary>The values the import last wrote, as a JSON object
    /// of field name to text.</summary>
    public string Imported { get; set; }
}
