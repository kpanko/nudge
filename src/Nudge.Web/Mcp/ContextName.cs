using Nudge.Core;

namespace Nudge.Web.Mcp;

/// <summary>How the tools find a context by the name they are
/// given.</summary>
public static class ContextName
{
    /// <summary>
    /// The context of this name, case ignored, or null if there is
    /// none. The database keeps names apart only in ASCII letters'
    /// case, so two contexts can share a name in another case, such
    /// as <c>été</c> and <c>ÉTÉ</c>: then the one of exactly this
    /// name is meant, and with none such the name is refused.
    /// </summary>
    /// <param name="refuse">Makes the refusal from its
    /// reason.</param>
    public static Context? Find(
        IEnumerable<Context> contexts,
        string name,
        Func<string, Exception> refuse)
    {
        var matches = contexts
            .Where(
                c => string.Equals(
                    c.Name,
                    name,
                    StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count <= 1)
        {
            return matches.SingleOrDefault();
        }

        return matches.SingleOrDefault(
                c => string.Equals(c.Name, name, StringComparison.Ordinal))
            ?? throw refuse(
                $"The name '{name}' matches more than one context ("
                + string.Join(
                    ", ",
                    matches
                        .Select(c => c.Name)
                        .Order(StringComparer.Ordinal))
                + "). Give the exact name.");
    }
}
