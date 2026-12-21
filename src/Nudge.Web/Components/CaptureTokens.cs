using System.Text.RegularExpressions;
using Nudge.Core;

namespace Nudge.Web.Components;

/// <summary>A project or context a capture can name, by its name.
/// </summary>
public sealed record CaptureName(
    Guid Id,
    string Name);

/// <summary>The projects and contexts a capture can name with # and
/// @.</summary>
public sealed record CaptureNames(
    IReadOnlyList<CaptureName> Projects,
    IReadOnlyList<CaptureName> Contexts)
{
    /// <summary>No names: only priorities and deadlines are read.
    /// </summary>
    public static readonly CaptureNames None = new([], []);

    /// <summary>The projects and contexts that are not deleted.
    /// </summary>
    public static CaptureNames Of(
        IEnumerable<Project> projects,
        IEnumerable<Context> contexts)
    {
        return new CaptureNames(
            projects
                .Where(p => !p.IsDeleted)
                .Select(p => new CaptureName(p.Id, p.Name))
                .ToList(),
            contexts
                .Where(c => !c.IsDeleted)
                .Select(c => new CaptureName(c.Id, c.Name))
                .ToList());
    }
}

/// <summary>What kind of word a <see cref="CaptureToken"/> is.
/// </summary>
public enum CaptureTokenKind
{
    /// <summary>#name: the item's project.</summary>
    Project,

    /// <summary>@name: one of the item's contexts.</summary>
    Context,

    /// <summary>p1 to p4: the item's priority.</summary>
    Priority,

    /// <summary>{day}: the item's deadline.</summary>
    Deadline,
}

/// <summary>One word of a capture read as something other than the
/// title: its place in the text, from <see cref="Start"/> up to but
/// not including <see cref="End"/>, and what it sets.</summary>
public sealed record CaptureToken(
    CaptureTokenKind Kind,
    int Start,
    int End,
    CaptureName? Name = null,
    Priority? Priority = null,
    DateOnly? Deadline = null);

/// <summary>A capture with its tokens read: the tokens, and the text
/// left once they are cut out, which is where the date words and the
/// title are read from.</summary>
public sealed record CaptureCut(
    IReadOnlyList<CaptureToken> Tokens,
    string Rest);

/// <summary>
/// The words of a capture that are read as Todoist's Quick Add reads
/// them, anywhere in the line: "#Home" files the item in the project
/// named Home, "@phone" gives it the context named phone, "p1" to
/// "p4" give it a priority (p1 the highest, p4 none) and "{friday}"
/// gives it a deadline. Each starts the line or follows a space or a
/// tab, and ends the line or is followed by one.
/// </summary>
/// <remarks>
/// A name may have spaces in it: the longest project or context name
/// that follows the mark is the one read, and a name no project or
/// context has stays in the title. Names are matched with only A to
/// Z folded (<see cref="CapturePhrase.AsciiLower"/>). A deadline
/// takes the day words a due date does: today, tomorrow, a weekday
/// or "next" and a weekday. When there is more than one project,
/// priority or deadline, the last one is read; every one is cut out.
/// A line that would be left with no title keeps all its words as
/// the title. The capture box's script (CaptureBox.razor.js) and the
/// phone (CaptureText.kt) read the words the same way; the cases in
/// testdata/capture-cases.json hold all three to it.
/// </remarks>
public static class CaptureTokens
{
    private static readonly Regex DayWords = new(
        "^(?:today|tomorrow|(?:next[ \\t]+)?(?:sunday|monday|tuesday"
        + "|wednesday|thursday|friday|saturday))$",
        RegexOptions.CultureInvariant);

    private static bool IsBlank(char c)
    {
        return c is ' ' or '\t';
    }

    /// <summary>Whether a token ending just before
    /// <paramref name="end"/> ends a word there.</summary>
    private static bool EndsWord(
        string text,
        int end)
    {
        return end == text.Length || IsBlank(text[end]);
    }

    /// <summary>The tokens of a trimmed capture, and the text left
    /// once they are cut out, trimmed.</summary>
    public static CaptureCut Find(
        string text,
        CaptureNames names,
        DateOnly today)
    {
        var lowered = CapturePhrase.AsciiLower(text);
        var tokens = new List<CaptureToken>();
        var i = 0;
        while (i < text.Length)
        {
            var token = i == 0 || IsBlank(text[i - 1])
                ? TokenAt(text, lowered, i, names, today)
                : null;
            if (token is null)
            {
                i++;
                continue;
            }

            tokens.Add(token);
            i = token.End;
        }

        if (tokens.Count == 0)
        {
            return new CaptureCut([], text);
        }

        var rest = CapturePhrase.Trim(Cut(text, tokens));
        return rest.Length == 0
            ? new CaptureCut([], text)
            : new CaptureCut(tokens, rest);
    }

    /// <summary>The text with each token cut out, with the spaces and
    /// tabs after it, or, for one at the end, those before it.
    /// </summary>
    private static string Cut(
        string text,
        IReadOnlyList<CaptureToken> tokens)
    {
        var keep = new bool[text.Length];
        Array.Fill(keep, true);
        foreach (var token in tokens)
        {
            var start = token.Start;
            var end = token.End;
            while (end < text.Length && IsBlank(text[end]))
            {
                end++;
            }

            if (end == text.Length)
            {
                while (start > 0 && IsBlank(text[start - 1]))
                {
                    start--;
                }
            }

            for (var k = start; k < end; k++)
            {
                keep[k] = false;
            }
        }

        var kept = new System.Text.StringBuilder(text.Length);
        for (var k = 0; k < text.Length; k++)
        {
            if (keep[k])
            {
                kept.Append(text[k]);
            }
        }

        return kept.ToString();
    }

    private static CaptureToken? TokenAt(
        string text,
        string lowered,
        int i,
        CaptureNames names,
        DateOnly today)
    {
        switch (text[i])
        {
            case '#':
                return Named(
                    text,
                    lowered,
                    i,
                    names.Projects,
                    CaptureTokenKind.Project);
            case '@':
                return Named(
                    text,
                    lowered,
                    i,
                    names.Contexts,
                    CaptureTokenKind.Context);
            case 'p' or 'P'
                when i + 1 < text.Length
                    && text[i + 1] is >= '1' and <= '4'
                    && EndsWord(text, i + 2):
                return new CaptureToken(
                    CaptureTokenKind.Priority,
                    i,
                    i + 2,
                    Priority: PriorityOf(text[i + 1]));
            case '{':
                return Deadline(text, lowered, i, today);
            default:
                return null;
        }
    }

    /// <summary>p1 is the highest, as in Todoist; p4 is none.
    /// </summary>
    private static Priority PriorityOf(char digit)
    {
        return digit switch
        {
            '1' => Priority.High,
            '2' => Priority.Medium,
            '3' => Priority.Low,
            _ => Priority.None,
        };
    }

    /// <summary>The longest name after the mark at
    /// <paramref name="i"/> that ends a word, or null.</summary>
    private static CaptureToken? Named(
        string text,
        string lowered,
        int i,
        IReadOnlyList<CaptureName> names,
        CaptureTokenKind kind)
    {
        CaptureName? best = null;
        foreach (var name in names)
        {
            var wanted = CapturePhrase.AsciiLower(name.Name);
            var end = i + 1 + wanted.Length;
            if (wanted.Length > 0
                && end <= text.Length
                && (best is null || wanted.Length > best.Name.Length)
                && string.CompareOrdinal(
                    lowered,
                    i + 1,
                    wanted,
                    0,
                    wanted.Length) == 0
                && EndsWord(text, end))
            {
                best = name;
            }
        }

        return best is null
            ? null
            : new CaptureToken(kind, i, i + 1 + best.Name.Length, best);
    }

    private static CaptureToken? Deadline(
        string text,
        string lowered,
        int i,
        DateOnly today)
    {
        var close = text.IndexOf('}', i + 1);
        if (close < 0 || !EndsWord(text, close + 1))
        {
            return null;
        }

        var words = CapturePhrase.Trim(lowered[(i + 1)..close]);
        return DayWords.IsMatch(words)
            ? new CaptureToken(
                CaptureTokenKind.Deadline,
                i,
                close + 1,
                Deadline: CapturePhrase.Day(words, today))
            : null;
    }
}
