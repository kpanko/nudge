using System.Globalization;
using Nudge.Core;

namespace Nudge.Web.Mcp;

/// <summary>
/// Items, projects and priorities as planning-agent's Todoist tools
/// write them, so that its prompts read Nudge's answers as they read
/// Todoist's: <c>[id] title | due: 2026-12-10 (recurring) | p1
/// [contexts]</c>. Ids are Nudge's.
/// </summary>
public static class TaskText
{
    /// <summary>The id <c>get_projects</c> gives the inbox, which in
    /// Nudge is a list, not a project.</summary>
    public const string InboxId = "inbox";

    /// <summary>One item on one line. A list other than Next actions,
    /// the duration and deadline, a deferral still to come, the mark
    /// that the item is not to be moved by an agent's replan, and
    /// completion are added at the end.</summary>
    public static string Line(
        Item item,
        DateOnly today)
    {
        var due = item.DueDate is { } date
            ? Date(date)
                + (item.DueTime is { } time ? " " + Time(time) : "")
            : "no due date";
        var recurring = item.Recurrence is null ? "" : " (recurring)";
        var contexts = item.Contexts.Count == 0
            ? ""
            : " ["
                + string.Join(
                    ", ",
                    item.Contexts
                        .Select(context => context.Name)
                        .Order(StringComparer.OrdinalIgnoreCase))
                + "]";
        var text = $"[{item.Id}] {item.Title} | due: {due}{recurring}"
            + $" | {Priority(item.Priority)}{contexts}";
        if (ListName(item.State) is { } list)
        {
            text += $" | list: {list}";
        }

        if (item.Duration is { } minutes)
        {
            text += $" | duration: {Components.Words.Duration(minutes)}";
        }

        if (item.Deadline is { } deadline)
        {
            text += $" | deadline: {Date(deadline)}";
        }

        if (item.DeferUntil is { } until && until > today)
        {
            text += $" | deferred until {Date(until)}";
        }

        // In Todoist this was the no_reschedule label, which the
        // agent saw among the labels.
        if (item.DoNotAutoReschedule)
        {
            text += " | no auto-reschedule";
        }

        if (item.IsCompleted)
        {
            text += " | completed";
        }

        return text;
    }

    /// <summary>Nudge's priority as Todoist names it: high is p1,
    /// none is p4.</summary>
    public static string Priority(Priority priority)
    {
        return priority switch
        {
            Core.Priority.High => "p1",
            Core.Priority.Medium => "p2",
            Core.Priority.Low => "p3",
            _ => "p4",
        };
    }

    /// <summary>Todoist's priority number, 4 (p1, highest) to 1 (p4,
    /// lowest), as Nudge's.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Not 1 to 4.
    /// </exception>
    public static Priority FromTodoist(int priority)
    {
        return priority switch
        {
            4 => Core.Priority.High,
            3 => Core.Priority.Medium,
            2 => Core.Priority.Low,
            1 => Core.Priority.None,
            _ => throw new ArgumentOutOfRangeException(
                nameof(priority),
                priority,
                "priority must be 1 (p4, lowest) to 4 (p1, highest)."),
        };
    }

    /// <summary>A project's name with those of the projects above it,
    /// as <c>Home / Kitchen</c>.</summary>
    public static string ProjectPath(Project project)
    {
        return string.Join(
            " / ",
            project.Ancestors()
                .Reverse()
                .Append(project)
                .Select(p => p.Name));
    }

    public static string Date(DateOnly date)
    {
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public static string Time(TimeOnly time)
    {
        return time.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>The list's name, or null for Next actions, the
    /// list a Todoist task with no other mark is on.</summary>
    private static string? ListName(ItemState state)
    {
        return state switch
        {
            ItemState.Inbox => "inbox",
            ItemState.WaitingFor => "waiting for",
            ItemState.Someday => "someday",
            _ => null,
        };
    }
}
