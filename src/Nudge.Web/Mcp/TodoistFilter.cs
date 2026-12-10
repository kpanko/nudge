using System.Globalization;
using Nudge.Core;

namespace Nudge.Web.Mcp;

/// <summary>What a filter's words refer to: the owner's day and
/// time, and the contexts and projects there are.</summary>
public sealed record FilterScope(
    DateOnly Today,
    TimeOnly Now,
    IReadOnlyList<Context> Contexts,
    IReadOnlyList<Project> Projects);

/// <summary>A filter that cannot be read; the message says why and
/// what can.</summary>
public sealed class FilterRefused(string message) : Exception(message);

/// <summary>
/// The part of Todoist's filter language that <c>find_tasks</c>
/// reads: the words below, joined with <c>&amp;</c> (and),
/// <c>|</c> or <c>,</c> (or; Todoist shows the parts of a comma
/// apart, here they are one list), <c>!</c> (not) and parentheses.
/// Anything else is refused with this list, rather than read as
/// something it may not mean.
/// </summary>
public static class TodoistFilter
{
    public const string Supported =
        "today, tomorrow, overdue, no date, recurring, p1 to p4,"
        + " @context, #project, ##project (with the projects under"
        + " it), #inbox, due before: DATE, due after: DATE, due: DATE"
        + " (or due on: DATE), search: TEXT; DATE is YYYY-MM-DD, today"
        + " or tomorrow; joined with &, |, ',', ! and parentheses.";

    /// <summary>The longest query read.</summary>
    public const int MaxLength = 1000;

    private const string Operators = "&|,()!";

    /// <summary>The filter as a test of an item.</summary>
    /// <exception cref="FilterRefused">The query is not one this
    /// reads.</exception>
    public static Func<Item, bool> Parse(
        string query,
        FilterScope scope)
    {
        // The parser and the test it builds recurse once per term and
        // operator; a stack overflow would stop the whole app.
        if (query.Length > MaxLength)
        {
            throw Refused(
                $"The query is longer than {MaxLength} characters.");
        }

        var parser = new Parser(Tokens(query), scope);
        var test = parser.Or();
        if (!parser.AtEnd)
        {
            throw Refused($"Unexpected '{parser.Next}' in the query.");
        }

        return test;
    }

    private static List<string> Tokens(string query)
    {
        var tokens = new List<string>();
        var term = new System.Text.StringBuilder();
        foreach (var c in query)
        {
            if (Operators.Contains(c, StringComparison.Ordinal))
            {
                Flush();
                tokens.Add(c.ToString());
            }
            else
            {
                term.Append(c);
            }
        }

        Flush();
        return tokens;

        void Flush()
        {
            var text = term.ToString().Trim();
            if (text.Length > 0)
            {
                tokens.Add(text);
            }

            term.Clear();
        }
    }

    private static FilterRefused Refused(string why)
    {
        return new FilterRefused($"{why} Supported: {Supported}");
    }

    private delegate bool DueTest(
        DateOnly? due,
        DateOnly date);

    private sealed class Parser(
        List<string> tokens,
        FilterScope scope)
    {
        private int _at;

        public bool AtEnd => _at == tokens.Count;

        public string Next => tokens[_at];

        public Func<Item, bool> Or()
        {
            var test = And();
            while (Take("|") || Take(","))
            {
                var left = test;
                var right = And();
                test = item => left(item) || right(item);
            }

            return test;
        }

        private Func<Item, bool> And()
        {
            var test = Not();
            while (Take("&"))
            {
                var left = test;
                var right = Not();
                test = item => left(item) && right(item);
            }

            return test;
        }

        private Func<Item, bool> Not()
        {
            if (Take("!"))
            {
                var inner = Not();
                return item => !inner(item);
            }

            if (Take("("))
            {
                var inner = Or();
                if (!Take(")"))
                {
                    throw Refused("A '(' is not closed.");
                }

                return inner;
            }

            if (AtEnd)
            {
                throw Refused("The query ends where a term is needed.");
            }

            var term = tokens[_at];
            if (term.Length == 1 && Operators.Contains(term[0]))
            {
                throw Refused($"Unexpected '{term}' in the query.");
            }

            _at++;
            return Term(term);
        }

        private bool Take(string token)
        {
            if (!AtEnd && tokens[_at] == token)
            {
                _at++;
                return true;
            }

            return false;
        }

        /// <param name="term">Trimmed already.</param>
        private Func<Item, bool> Term(string term)
        {
            // The words of the syntax may be spaced any way; a name or
            // search text after them is kept as written, inner spaces
            // and all.
            var words = string.Join(
                ' ',
                term.Split(
                    [' ', '\t'],
                    StringSplitOptions.RemoveEmptyEntries));
            var lower = words.ToLowerInvariant();
            var today = scope.Today;
            switch (lower)
            {
                case "today":
                    return item => item.DueDate == today;
                case "tomorrow":
                    return item => item.DueDate == today.AddDays(1);
                case "overdue":
                    var now = scope.Now;
                    return item => item.DueDate < today
                        || (item.DueDate == today && item.DueTime < now);
                case "no date":
                case "no due date":
                    return item => item.DueDate is null;
                case "recurring":
                    return item => item.Recurrence is not null;
                case "p1":
                    return item => item.Priority == Priority.High;
                case "p2":
                    return item => item.Priority == Priority.Medium;
                case "p3":
                    return item => item.Priority == Priority.Low;
                case "p4":
                    return item => item.Priority == Priority.None;
                case "#inbox":
                    return item => item.State == ItemState.Inbox;
            }

            if (lower.StartsWith("search:", StringComparison.Ordinal))
            {
                var needle = term["search:".Length..].Trim();
                if (needle.Length == 0)
                {
                    throw Refused("search: needs the text to find.");
                }

                return item => item.Title.Contains(
                    needle,
                    StringComparison.OrdinalIgnoreCase);
            }

            if (Due(lower) is { } due)
            {
                return due;
            }

            if (term.StartsWith('@'))
            {
                var name = term[1..];
                var context = ContextName.Find(scope.Contexts, name, Refused)
                    ?? throw Refused($"There is no context '{name}'.");
                return item => item.Contexts.Any(c => c.Id == context.Id);
            }

            if (term.StartsWith("##", StringComparison.Ordinal))
            {
                var ids = Projects(term[2..])
                    .Select(project => project.Id)
                    .ToHashSet();
                return item => item.Project is { } project
                    && (ids.Contains(project.Id)
                        || project.Ancestors().Any(p => ids.Contains(p.Id)));
            }

            if (term.StartsWith('#'))
            {
                var ids = Projects(term[1..])
                    .Select(project => project.Id)
                    .ToHashSet();
                return item => item.Project is { } project
                    && ids.Contains(project.Id);
            }

            throw Refused($"'{words}' is not a filter this server reads.");
        }

        private List<Project> Projects(string name)
        {
            var found = scope.Projects
                .Where(
                    p => string.Equals(
                        p.Name,
                        name,
                        StringComparison.OrdinalIgnoreCase))
                .ToList();
            return found.Count > 0
                ? found
                : throw Refused($"There is no project '{name}'.");
        }

        /// <summary>The due-date words, and how each compares an
        /// item's due date with the date given. An item with no due
        /// date matches none.</summary>
        private static readonly (string Prefix, DueTest Test)[] DueTests =
            [
                ("due before:", (due, date) => due < date),
                ("due after:", (due, date) => due > date),
                ("due on:", (due, date) => due == date),
                ("due:", (due, date) => due == date),
            ];

        private Func<Item, bool>? Due(string lower)
        {
            foreach (var (prefix, test) in DueTests)
            {
                if (lower.StartsWith(prefix, StringComparison.Ordinal))
                {
                    var date = Date(lower[prefix.Length..].Trim());
                    return item => test(item.DueDate, date);
                }
            }

            return null;
        }

        private DateOnly Date(string text)
        {
            return text switch
            {
                "today" => scope.Today,
                "tomorrow" => scope.Today.AddDays(1),
                _ => DateOnly.TryParseExact(
                    text,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var date)
                    ? date
                    : throw Refused($"'{text}' is not a date."),
            };
        }
    }
}
