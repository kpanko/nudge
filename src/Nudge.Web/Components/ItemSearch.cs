using Nudge.Core;

namespace Nudge.Web.Components;

/// <summary>What a search found: projects whose names match, open
/// items in order, at most <see cref="ItemSearch.MaxItems"/>.
/// </summary>
/// <param name="Capped">More items matched than are shown.</param>
public sealed record SearchResults(
    IReadOnlyList<Project> Projects,
    IReadOnlyList<Item> Items,
    bool Capped)
{
    public static readonly SearchResults None = new([], [], false);
}

/// <summary>A run of a title, matched by a word of the search or not.
/// </summary>
public readonly record struct TitlePart(
    string Text,
    bool Matched);

/// <summary>
/// The search page's rules. Every word typed (split on white space)
/// must appear in the text, as part of a word, ignoring case, by
/// Unicode's simple case mapping (culture-invariant: "é" finds "É").
/// An item matches when each word is in its title or its notes; a
/// project when each is in its name. Only open items are searched.
/// </summary>
public static class ItemSearch
{
    /// <summary>How many items are shown at most.</summary>
    public const int MaxItems = 50;

    private const StringComparison Ignoring =
        StringComparison.OrdinalIgnoreCase;

    /// <summary>The words of a query, each once.</summary>
    public static IReadOnlyList<string> Words(string? query)
    {
        return (query ?? "")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Whether every word is in the text; never for no
    /// words.</summary>
    public static bool Matches(
        string? text,
        IReadOnlyList<string> words)
    {
        return words.Count > 0
            && words.All(word => (text ?? "").Contains(word, Ignoring));
    }

    /// <summary>
    /// What a query finds: projects whose names match, by name, and
    /// open items with each word in the title or the notes. Items
    /// whose title holds every word come before those found by their
    /// notes, then by due date (undated last), then by title.
    /// Nothing for a query of no words.
    /// </summary>
    public static SearchResults Find(
        IEnumerable<Item> items,
        IEnumerable<Project> projects,
        string? query)
    {
        var words = Words(query);
        if (words.Count == 0)
        {
            return SearchResults.None;
        }

        var found = items
            .Where(item => !item.IsCompleted && !item.IsDeleted)
            .Where(
                item => words.All(
                    word => item.Title.Contains(word, Ignoring)
                        || item.Notes.Contains(word, Ignoring)))
            .OrderBy(item => !Matches(item.Title, words))
            .ThenBy(item => item.DueDate ?? DateOnly.MaxValue)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id)
            .Take(MaxItems + 1)
            .ToList();
        var capped = found.Count > MaxItems;
        if (capped)
        {
            found.RemoveAt(MaxItems);
        }

        return new SearchResults(
            projects
                .Where(project => !project.IsDeleted)
                .Where(project => Matches(project.Name, words))
                .OrderBy(
                    project => project.Name,
                    StringComparer.OrdinalIgnoreCase)
                .ThenBy(project => project.Id)
                .ToList(),
            found,
            capped);
    }

    /// <summary>The title in runs, those that a word matched marked,
    /// to be shown bold. Overlapping matches make one run.</summary>
    public static IReadOnlyList<TitlePart> Highlight(
        string title,
        IReadOnlyList<string> words)
    {
        var marked = new bool[title.Length];
        foreach (var word in words)
        {
            var at = title.IndexOf(word, Ignoring);
            while (at >= 0)
            {
                Array.Fill(marked, true, at, word.Length);
                at = title.IndexOf(word, at + 1, Ignoring);
            }
        }

        var parts = new List<TitlePart>();
        var start = 0;
        for (var i = 1; i <= title.Length; i++)
        {
            if (i == title.Length || marked[i] != marked[start])
            {
                parts.Add(new TitlePart(title[start..i], marked[start]));
                start = i;
            }
        }

        return parts;
    }
}
