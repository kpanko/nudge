using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Extensions.Skills;
using Nudge.Web.Auth;

namespace Nudge.Web.Mcp;

/// <summary>
/// The MCP server: the planning skills, and the tools planning-agent
/// calls, with the names, parameters and text results of its Todoist
/// tools, over Streamable HTTP at <see cref="Path"/>. See
/// DECISIONS.md, 2026-12-08 "MCP server design".
/// </summary>
public static class McpSetup
{
    public const string Path = "/mcp";

    public static IServiceCollection AddNudgeMcp(
        this IServiceCollection services)
    {
        services
            .AddMcpServer(
                options => options.ServerInfo = new()
                {
                    Name = "nudge",
                    Version = AppVersion.Current.Number,
                })
            // No sessions: nothing to lose when the app restarts, and
            // each request stands alone, as the API's do.
            .WithHttpTransport(options => options.Stateless = true)
            .WithTools<NudgeTools>()
            .WithTools<PlanningSkills>()
            .WithSkillPackages(PlanningSkills.Packages());
        services.AddScoped<McpWrites>();
        return services;
    }

    /// <summary>
    /// Maps the server. Only an API token lets a request in: the
    /// owner's sign-in cookie is not read here, so a page elsewhere
    /// that the owner's browser opens cannot call the tools.
    /// </summary>
    public static IEndpointConventionBuilder MapNudgeMcp(
        this IEndpointRouteBuilder app)
    {
        return app.MapMcp(Path)
            .RequireAuthorization(
                new AuthorizationPolicyBuilder(
                        ApiTokenAuthentication.Scheme)
                    .RequireAuthenticatedUser()
                    .Build());
    }
}
