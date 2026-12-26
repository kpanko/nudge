using Nudge.Core;

namespace Nudge.Web.Components;

/// <summary>
/// What a write from the web UI did, in words, for the change log:
/// what happened to which item, such as "Completed 'Water the
/// plants'; next on Tue 8 Dec". The Undo bar and the Changes page
/// show it as it is. Dates are absolute, never "Tomorrow", since the
/// words are kept and read later. Each is worked out in the write's
/// transaction, after its work, so it says what the write did and
/// not what the page asked for.
/// </summary>
public static class ChangeWords
{
    private const string UndidPrefix = "Undid: ";
    private const string RedidPrefix = "Redid: ";

    /// <summary>"Added 'meeting notes' to the inbox, due Mon 7 Dec",
    /// and the repeat in words when there is one, then the contexts,
    /// priority and deadline: what was read from the line, so that a
    /// misread is seen at once.</summary>
    public static string Captured(
        Item item,
        DateOnly today)
    {
        var place = item.Project is { } project
            ? project.Name
            : ListName(item.State);
        var text = $"Added {Quoted(item.Title)} to {place}";
        if (item.DueDate is { } due)
        {
            text += $", due {Plain.Absolute(due, today)}";
        }

        if (item.Recurrence is { } recurrence
            && Plain.RuleWords(recurrence.Rule) is { Length: > 0 } words)
        {
            text += ", " + LowerFirst(words);
        }

        foreach (var context in item.Contexts.OrderBy(c => c.Name))
        {
            text += $", @{context.Name}";
        }

        if (item.Priority != Priority.None)
        {
            text += ", " + LowerFirst(Words.Priority(item.Priority));
        }

        if (item.Deadline is { } deadline)
        {
            text += $", deadline {Plain.Absolute(deadline, today)}";
        }

        return text;
    }

    public static string Completed(
        Item item,
        DateOnly today)
    {
        var text = $"Completed {Quoted(item.Title)}";
        return !item.IsCompleted && item.OccurrenceDate is { } next
            ? $"{text}; next on {Plain.Absolute(next, today)}"
            : text;
    }

    /// <summary>An edit of the properties named in
    /// <paramref name="present"/> (in JSON), as the inbox and the item
    /// page send them: one at a time, or the list, project and defer
    /// date together.</summary>
    public static string Edited(
        Item item,
        string titleBefore,
        IReadOnlySet<string> present,
        DateOnly today)
    {
        var title = Quoted(item.Title);
        if (present.SetEquals(["list", "projectId", "deferUntil"]))
        {
            return Processed(item, today);
        }

        if (present.Count != 1)
        {
            return $"Edited {title}";
        }

        return present.Single() switch
        {
            "title" => $"Renamed {Quoted(titleBefore)} to {title}",
            "notes" => $"Changed the notes of {title}",
            "list" => $"Moved {title} to {ListName(item.State)}",
            "priority" => $"Set {title} to "
                + LowerFirst(Words.Priority(item.Priority)),
            "projectId" => item.Project is { } project
                ? $"Moved {title} to the project {project.Name}"
                : $"Took {title} out of its project",
            "deferUntil" => item.DeferUntil is { } until
                ? $"Deferred {title} until {Plain.Absolute(until, today)}"
                : $"Stopped deferring {title}",
            "doNotAutoReschedule" => item.DoNotAutoReschedule
                ? $"Set {title} not to reschedule on its own"
                : $"Set {title} to reschedule on its own",
            "duration" => item.Duration is { } minutes
                ? $"Set the duration of {title} to"
                    + $" {Words.Duration(minutes)}"
                : $"Cleared the duration of {title}",
            "deadline" => item.Deadline is { } deadline
                ? $"Set the deadline of {title} to"
                    + $" {Plain.Absolute(deadline, today)}"
                : $"Cleared the deadline of {title}",
            _ => $"Edited {title}",
        };
    }

    /// <summary>A due date or time set: the date, with the time if
    /// the item has one; or the time alone when only it was sent.
    /// </summary>
    public static string Rescheduled(
        Item item,
        bool timeOnly,
        DateOnly today)
    {
        var title = Quoted(item.Title);
        if (timeOnly)
        {
            return item.DueTime is { } time
                ? $"Changed the due time of {title} to {Words.Time(time)}"
                : $"Cleared the due time of {title}";
        }

        var due = item.DueDate is { } date
            ? Plain.Absolute(date, today)
            : "none";
        if (item.DueTime is { } at)
        {
            due += " " + Words.Time(at);
        }

        return $"Changed the due date of {title} to {due}";
    }

    public static string DueCleared(Item item)
    {
        return $"Cleared the due date of {Quoted(item.Title)}";
    }

    public static string Repeating(
        Item item,
        DateOnly today)
    {
        var title = Quoted(item.Title);
        if (item.Recurrence is not { } recurrence)
        {
            return $"Changed how {title} repeats";
        }

        // A rule the words cannot say is given as written, as
        // Plain.Repeat gives it, and not lowercased.
        var rule = Plain.Repeat(recurrence.Rule, recurrence.Mode);
        var text = Plain.RuleWords(recurrence.Rule) is null
            ? $"Set {title} to repeat by the rule {rule}"
            : $"Set {title} to repeat {LowerFirst(rule)}";
        return item.DueDate is { } due
            ? $"{text}; next on {Plain.Absolute(due, today)}"
            : text;
    }

    public static string StoppedRepeating(Item item)
    {
        return $"Stopped repeating {Quoted(item.Title)}";
    }

    public static string Deleted(Item item)
    {
        return $"Deleted {Quoted(item.Title)}";
    }

    public static string ContextAdded(
        Item item,
        string? context)
    {
        return context is null
            ? $"Added a context to {Quoted(item.Title)}"
            : $"Added the context {context} to {Quoted(item.Title)}";
    }

    public static string ContextRemoved(
        Item item,
        string? context)
    {
        return context is null
            ? $"Removed a context from {Quoted(item.Title)}"
            : $"Removed the context {context} from {Quoted(item.Title)}";
    }

    public static string ReminderAdded(
        Item item,
        int offsetMinutes)
    {
        var when = Plain.ReminderOffset(
            TimeSpan.FromMinutes(offsetMinutes),
            item.DueTime);
        return $"Added a reminder to {Quoted(item.Title)}, "
            + LowerFirst(when);
    }

    public static string ReminderRemoved(Item item)
    {
        return $"Removed a reminder from {Quoted(item.Title)}";
    }

    public static string ProjectCreated(string name)
    {
        return $"Created the project {Quoted(name)}";
    }

    /// <summary>An edit of a project from its page: a new name, a new
    /// parent, whether it is a checklist, or several of these.
    /// <paramref name="parent"/> is the parent's name after the move,
    /// or null for the top level; <paramref name="checklist"/> is null
    /// if that was not changed.</summary>
    public static string ProjectEdited(
        string nameBefore,
        string name,
        bool renamed,
        bool moved,
        string? parent,
        bool? checklist = null)
    {
        if (checklist is { } made)
        {
            var kind = made ? "a checklist" : "an ordinary project";
            return renamed || moved
                ? ProjectEdited(nameBefore, name, renamed, moved, parent)
                    + $" and made it {kind}"
                : $"Made the project {Quoted(name)} {kind}";
        }

        var where = parent is null
            ? "to the top level"
            : $"into {Quoted(parent)}";
        if (renamed && moved)
        {
            return $"Renamed the project {Quoted(nameBefore)} to"
                + $" {Quoted(name)} and moved it {where}";
        }

        if (moved)
        {
            return $"Moved the project {Quoted(name)} {where}";
        }

        return renamed
            ? $"Renamed the project {Quoted(nameBefore)} to {Quoted(name)}"
            : $"Edited the project {Quoted(name)}";
    }

    /// <summary>A project deleted with everything under it.</summary>
    public static string ProjectDeleted(string name)
    {
        return $"Deleted the project {Quoted(name)}";
    }

    public static string ContextCreated(string name)
    {
        return $"Created the context {Quoted(name)}";
    }

    /// <summary>An undo, named by what it took back: "Undid:" and the
    /// change's own words. Taking back an undo is "Redid:", and
    /// taking that back is "Undid:" again, so the words do not pile
    /// up.</summary>
    public static string Undid(string undone)
    {
        if (undone.StartsWith(UndidPrefix, StringComparison.Ordinal))
        {
            return RedidPrefix + undone[UndidPrefix.Length..];
        }

        if (undone.StartsWith(RedidPrefix, StringComparison.Ordinal))
        {
            return UndidPrefix + undone[RedidPrefix.Length..];
        }

        return UndidPrefix + undone;
    }

    /// <summary>A change's words as the Undo bar shows them, as a
    /// sentence, without the change's number; "Done." for a change
    /// recorded with no words.</summary>
    public static string Sentence(string description)
    {
        var text = description.Trim();
        if (text.Length == 0)
        {
            return "Done.";
        }

        return text[^1] is '.' or '!' or '?' ? text : text + ".";
    }

    /// <summary>The lists by the names their pages have.</summary>
    public static string ListName(ItemState state)
    {
        return state switch
        {
            ItemState.Inbox => "the inbox",
            ItemState.NextAction => "Next actions",
            _ => Words.List(state),
        };
    }

    /// <summary>"Moved 'Book recommendation from Sam' to Next actions
    /// · Work", and the defer date when there is one.</summary>
    private static string Processed(
        Item item,
        DateOnly today)
    {
        var text = $"Moved {Quoted(item.Title)} to {ListName(item.State)}";
        if (item.Project is { } project)
        {
            text += $" · {project.Name}";
        }

        if (item.DeferUntil is { } until)
        {
            text += $", deferred until {Plain.Absolute(until, today)}";
        }

        return text;
    }

    private static string Quoted(string title)
    {
        return $"'{title}'";
    }

    private static string LowerFirst(string words)
    {
        return words.Length == 0
            ? words
            : char.ToLowerInvariant(words[0]) + words[1..];
    }
}
