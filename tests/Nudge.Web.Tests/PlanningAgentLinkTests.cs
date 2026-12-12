using Microsoft.Extensions.Configuration;

namespace Nudge.Web.Tests;

/// <summary>Where the menu's Planning agent link goes.</summary>
public sealed class PlanningAgentLinkTests
{
    private static string? From(string? url)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [PlanningAgentLink.Setting] = url,
                })
            .Build();
        return PlanningAgentLink.From(configuration);
    }

    [Fact]
    public void Link_IsTheDeployedAgent_WhenNothingIsSet()
    {
        Assert.Equal(PlanningAgentLink.Default, From(null));
    }

    [Fact]
    public void Link_IsTheOneConfigured()
    {
        Assert.Equal(
            "http://localhost:8080/",
            From(" http://localhost:8080 "));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("planning-agent.example")]
    [InlineData("javascript:alert(1)")]
    public void Link_IsHidden_WhenEmptyOrNotAWebAddress(string url)
    {
        Assert.Null(From(url));
    }
}
