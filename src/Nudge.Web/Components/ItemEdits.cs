using Nudge.Core;
using Nudge.Web.Api;

namespace Nudge.Web.Components;

/// <summary>
/// The item page's writes, each made from what its fields hold, as
/// text, the way the page's forms were read when they were posted.
/// An edit sends only the one property it changes, so a page left
/// open does not put back what was changed elsewhere since. The due
/// time and the reminder presets are worked out from the item as it
/// is now, read in a scope of its own, not as the page last read it.
/// Every write goes through <see cref="WebWrites"/>.
/// </summary>
public sealed class ItemEdits(
    WebWrites writes,
    IServiceScopeFactory scopes)
{
    public Task<WebWriteResult> TitleAsync(
        string key,
        Guid id,
        string title)
    {
        var trimmed = title.Trim();
        return trimmed.Length == 0
            ? Invalid("Give the item a title.")
            : EditAsync(key, id, new ItemPatch { Title = trimmed }, "title");
    }

    public Task<WebWriteResult> NotesAsync(
        string key,
        Guid id,
        string notes)
    {
        return EditAsync(key, id, new ItemPatch { Notes = notes }, "notes");
    }

    public Task<WebWriteResult> ListAsync(
        string key,
        Guid id,
        string list)
    {
        return Words.TryEnum<ItemState>(list, out var state)
            ? EditAsync(key, id, new ItemPatch { List = state }, "list")
            : Invalid("Choose a list.");
    }

    public Task<WebWriteResult> PriorityAsync(
        string key,
        Guid id,
        string priority)
    {
        return Words.TryEnum<Priority>(priority, out var chosen)
            ? EditAsync(
                key,
                id,
                new ItemPatch { Priority = chosen },
                "priority")
            : Invalid("Choose a priority.");
    }

    public Task<WebWriteResult> ProjectAsync(
        string key,
        Guid id,
        string projectId)
    {
        return Words.TryGuid(projectId, out var project)
            ? EditAsync(
                key,
                id,
                new ItemPatch { ProjectId = project },
                "projectId")
            : Invalid("Choose a project.");
    }

    public Task<WebWriteResult> DoNotAutoRescheduleAsync(
        string key,
        Guid id,
        bool value)
    {
        return EditAsync(
            key,
            id,
            new ItemPatch { DoNotAutoReschedule = value },
            "doNotAutoReschedule");
    }

    /// <summary>An empty date stops deferring.</summary>
    public Task<WebWriteResult> DeferAsync(
        string key,
        Guid id,
        string deferUntil)
    {
        return Words.TryDate(deferUntil, out var until)
            ? writes.DeferAsync(key, id, until)
            : Invalid("Give the date as yyyy-mm-dd.");
    }

    /// <summary>
    /// Sets the due date and time. A date or a time left as it was
    /// shown is the item's as it is now: a page left open does not put
    /// back a due date changed elsewhere, and the stored time is kept
    /// exactly, fractions of a second the field cannot show included.
    /// A shown value of null means that field was the one changed, so
    /// it is taken as sent even if it equals what was shown. A date
    /// emptied clears the due date; a time needs a date.
    /// </summary>
    public async Task<WebWriteResult> DueAsync(
        string key,
        Guid id,
        string date,
        string time,
        string? dateShown,
        string? timeShown)
    {
        var current = await ItemAsync(id);
        var dateKept = date == dateShown;
        if (string.IsNullOrWhiteSpace(date)
            && !(dateKept && current?.DueDate is not null))
        {
            if (!dateKept && current?.DueDate is not null)
            {
                return await writes.ClearDueAsync(key, id);
            }

            return string.IsNullOrWhiteSpace(time)
                ? WebWriteResult.Invalid("Give the due date as yyyy-mm-dd.")
                : WebWriteResult.Invalid(
                    "A time needs a date. Give the due date first.");
        }

        DateOnly day;
        if (dateKept && current?.DueDate is { } stored)
        {
            day = stored;
        }
        else if (dateKept && current is not null)
        {
            // Only the time was changed, but the due date shown has
            // been cleared since: setting the time would put it back.
            return WebWriteResult.Invalid(
                "The due date was cleared elsewhere. Set a date first.");
        }
        else if (Words.TryDate(date, out var typed) && typed is { } parsed)
        {
            day = parsed;
        }
        else
        {
            return WebWriteResult.Invalid("Give the due date as yyyy-mm-dd.");
        }

        if (time == timeShown)
        {
            return await writes.RescheduleAsync(
                key,
                id,
                day,
                current?.DueTime);
        }

        return Words.TryTime(time, out var at)
            ? await writes.RescheduleAsync(key, id, day, at)
            : WebWriteResult.Invalid("Give the time as hh:mm.");
    }

    public Task<WebWriteResult> ClearDueAsync(
        string key,
        Guid id)
    {
        return writes.ClearDueAsync(key, id);
    }

    /// <summary>Sets the repeat rule: a preset, or the typed rule
    /// under Custom (see <see cref="RepeatPresets.Resolve"/>), with
    /// its mode and an optional start.</summary>
    public Task<WebWriteResult> RepeatAsync(
        string key,
        Guid id,
        string preset,
        string rule,
        string ruleShown,
        string mode,
        string start)
    {
        if (!Words.TryEnum<RecurrenceMode>(mode, out var chosenMode)
            || !Words.TryDate(start, out var from))
        {
            return Invalid("Choose a mode, and give the start as a date.");
        }

        var chosen = RepeatPresets.Resolve(preset, rule, ruleShown);
        return chosen.Value is { } resolved
            ? writes.RepeatAsync(key, id, resolved, chosenMode, from)
            : Invalid(chosen.Error!);
    }

    public Task<WebWriteResult> StopRepeatingAsync(
        string key,
        Guid id)
    {
        return writes.StopRepeatingAsync(key, id);
    }

    /// <summary>Adds a reminder; a preset counts from the item's due
    /// time as it is now.</summary>
    public async Task<WebWriteResult> AddReminderAsync(
        string key,
        Guid id,
        string reminder,
        string offsetMinutes)
    {
        var current = await ItemAsync(id);
        var chosen = ReminderPresets.Resolve(
            reminder,
            offsetMinutes,
            current?.DueTime);
        return chosen.Value is { } minutes
            ? await writes.AddReminderAsync(key, id, minutes)
            : WebWriteResult.Invalid(chosen.Error!);
    }

    public Task<WebWriteResult> RemoveReminderAsync(
        string key,
        Guid id,
        Guid reminderId)
    {
        return writes.RemoveReminderAsync(key, id, reminderId);
    }

    public Task<WebWriteResult> AddContextAsync(
        string key,
        Guid id,
        string contextId)
    {
        return Words.TryGuid(contextId, out var context)
            && context is { } chosen
            ? writes.AddContextAsync(key, id, chosen)
            : Invalid("Choose a context.");
    }

    public Task<WebWriteResult> RemoveContextAsync(
        string key,
        Guid id,
        Guid contextId)
    {
        return writes.RemoveContextAsync(key, id, contextId);
    }

    /// <param name="occurrence">The occurrence shown, for a repeating
    /// item; a stale one is refused.</param>
    public Task<WebWriteResult> CompleteAsync(
        string key,
        Guid id,
        string occurrence)
    {
        return Words.TryDate(occurrence, out var day)
            ? writes.CompleteAsync(key, id, day)
            : Invalid("The occurrence is not a date.");
    }

    private Task<WebWriteResult> EditAsync(
        string key,
        Guid id,
        ItemPatch patch,
        string property)
    {
        return writes.EditAsync(
            key,
            id,
            patch,
            new HashSet<string> { property });
    }

    private async Task<Item?> ItemAsync(Guid id)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider
            .GetRequiredService<UiQueries>()
            .ItemAsync(id);
    }

    private static Task<WebWriteResult> Invalid(string message)
    {
        return Task.FromResult(WebWriteResult.Invalid(message));
    }
}
