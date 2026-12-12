namespace Nudge.Web;

/// <summary>
/// Where the header's menu sends the owner for the planning agent,
/// a separate app that plans the owner's days from Nudge's items.
/// It is the deployed agent unless <c>Nudge:PlanningAgentUrl</c>
/// (environment variable <c>Nudge__PlanningAgentUrl</c>) says
/// otherwise; an empty value hides the link.
/// </summary>
public static class PlanningAgentLink
{
    public const string Setting = "Nudge:PlanningAgentUrl";

    public const string Default = "https://planning-agent.fly.dev/";

    /// <summary>The address to link to, or null for none: an empty
    /// setting, or one that is not an absolute http(s) address.
    /// </summary>
    public static string? From(IConfiguration configuration)
    {
        var value = configuration[Setting];
        if (value is null)
        {
            return Default;
        }

        value = value.Trim();
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps
                || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.AbsoluteUri
            : null;
    }
}
