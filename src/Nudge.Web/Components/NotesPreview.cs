using System.Text.RegularExpressions;

namespace Nudge.Web.Components;

/// <summary>An item's notes as one line of plain text, for the quiet
/// preview under its title in a list: Markdown marks taken out, lines
/// run together, and cut short. The row's CSS cuts it again to the
/// width it has, with an ellipsis.</summary>
public static partial class NotesPreview
{
    /// <summary>More than a wide row shows, so the page does not carry
    /// long notes it will not draw.</summary>
    public const int MaxLength = 200;

    /// <summary>The preview, or null when the notes have no text to
    /// show.</summary>
    public static string? Of(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return null;
        }

        var lines = notes
            .Replace("\r\n", "\n")
            .Split('\n')
            .Select(Line)
            .Where(line => line.Length > 0);
        var text = Spaces().Replace(string.Join(' ', lines), " ").Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (text.Length <= MaxLength)
        {
            return text;
        }

        // Never cut between the two halves of a character such as an
        // emoji.
        var cut = char.IsHighSurrogate(text[MaxLength - 1])
            ? MaxLength - 1
            : MaxLength;
        return text[..cut].TrimEnd() + "…";
    }

    private static string Line(string line)
    {
        if (Rule().IsMatch(line))
        {
            return "";
        }

        line = Block().Replace(line, "");
        if (Rule().IsMatch(line) || Fence().IsMatch(line))
        {
            return "";
        }

        // Code spans are set aside first, so that their text stays as
        // written: no links or marks are taken out of it.
        var spans = new List<string>();
        line = line.Replace("\uE000", "").Replace("\uE001", "");
        line = Code().Replace(line, code =>
        {
            spans.Add(code.Groups[1].Value);
            return $"\uE000{spans.Count - 1}\uE001";
        });
        line = Image().Replace(line, "$1");
        line = Link().Replace(line, "$1");
        line = AutoLink().Replace(line, "$1");
        line = Strong().Replace(line, "$2");
        line = Emphasis().Replace(line, "$2");
        line = Strike().Replace(line, "$1");
        line = Span().Replace(
            line,
            span => spans[int.Parse(span.Groups[1].Value)]);
        return line.Trim();
    }

    /// <summary>What starts a line: quotes, headings, list markers and
    /// task boxes.</summary>
    [GeneratedRegex(
        @"^\s*(?:>\s*)*(?:#{1,6}\s+)?(?:(?:[-*+]|\d+[.)])\s+)?(?:\[[ xX]\]\s+)?")]
    private static partial Regex Block();

    [GeneratedRegex(@"^\s*(?:[-*_]\s*){3,}$")]
    private static partial Regex Rule();

    /// <summary>A fence line; a backtick fence's info string has no
    /// backticks, so ```milk``` is a code span instead.</summary>
    [GeneratedRegex(@"^\s*(?:`{3,}[^`]*|~{3,}.*)$")]
    private static partial Regex Fence();

    /// <summary>The destination may hold balanced brackets two deep,
    /// as in a_(b_(c)).</summary>
    [GeneratedRegex(@"!\[([^\]]*)\]\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)")]
    private static partial Regex Image();

    [GeneratedRegex(@"\[([^\]]+)\]\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"<((?:https?|mailto):[^>\s]+)>")]
    private static partial Regex AutoLink();

    [GeneratedRegex(@"`+([^`]+)`+")]
    private static partial Regex Code();

    [GeneratedRegex(@"(\*\*|__)(?=\S)(.+?)(?<=\S)\1")]
    private static partial Regex Strong();

    /// <summary>Single * or _ around words, but not inside one, such
    /// as snake_case.</summary>
    [GeneratedRegex(@"(?<![\w*])([*_])(?=\S)(.+?)(?<=\S)\1(?![\w*])")]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"~~(?=\S)(.+?)(?<=\S)~~")]
    private static partial Regex Strike();

    [GeneratedRegex("\uE000([0-9]+)\uE001")]
    private static partial Regex Span();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
