using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Extensions.Skills;
using ModelContextProtocol.Server;

namespace Nudge.Web.Mcp;

/// <summary>
/// The planning methods Nudge gives to a Claude that connects, as
/// skills (MCP's Skills extension) and, for a chat that does not load
/// skills, as the text of a tool. They hold the method only: nothing
/// about the owner belongs here, as the repository is public. The
/// owner's own rules come from planning-agent's notes at run time.
/// See DECISIONS.md, 2026-12-27.
/// </summary>
[McpServerToolType]
public sealed class PlanningSkills
{
    /// <summary>The skills' names. Each is a file in
    /// <c>Mcp/Skills</c>, built into the app. They are .txt because
    /// CI neither builds nor deploys a change to .md files alone.
    /// </summary>
    public static readonly IReadOnlyList<string> Names =
        ["plan-my-week", "replan-today"];

    public static IReadOnlyList<McpServerSkillPackage> Packages()
    {
        return Names
            .Select(
                name => McpServerSkillPackage.Create(
                    [McpServerSkillFile.FromText("SKILL.md", Text(name), null)],
                    null))
            .ToList();
    }

    [McpServerTool(Name = "get_planning_guide", ReadOnly = true)]
    [Description(
        "How to plan with the user. Read \"plan-my-week\" before a"
        + " weekly review or work on overdue tasks, and"
        + " \"replan-today\" before rearranging today, then follow it."
        + " Not needed if the skill of that name is already loaded.")]
    public static string GetPlanningGuide(
        [Description("\"plan-my-week\" or \"replan-today\".")]
        string guide)
    {
        return Names.Contains(guide, StringComparer.Ordinal)
            ? Text(guide)
            : throw new ModelContextProtocol.McpException(
                $"Error: There is no guide '{guide}'. The guides are: "
                + string.Join(", ", Names) + ".");
    }

    private static string Text(string name)
    {
        var resource = $"Nudge.Web.Mcp.Skills.{name}.txt";
        using var stream = typeof(PlanningSkills).Assembly
            .GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException(
                $"The app was built without {resource}.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
