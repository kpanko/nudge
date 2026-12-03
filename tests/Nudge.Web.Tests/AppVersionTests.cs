using System.Net;
using Nudge.Web.Auth;
using Nudge.Web.Tests.Ui;

namespace Nudge.Web.Tests;

/// <summary>
/// The version the app shows, so the owner can tell which build is
/// deployed.
/// </summary>
public class AppVersionTests(NudgeWebFactory factory)
    : IClassFixture<NudgeWebFactory>
{
    private const string Commit = "1a2b3c4d5e6f708192a3b4c5d6e7f80912a3b4c5";

    [Fact]
    public void Parse_SplitsNumberAndCommit()
    {
        var version = AppVersion.Parse("0.1.42+" + Commit);

        Assert.Equal("0.1.42", version.Number);
        Assert.Equal(Commit, version.Commit);
        Assert.Equal("1a2b3c4", version.ShortCommit);
        Assert.Equal("v0.1.42 · 1a2b3c4", version.Display);
    }

    [Theory]
    [InlineData("0.1.0")]
    [InlineData("0.1.0+")]
    public void Parse_WithoutCommit_ShowsTheNumberAlone(string informational)
    {
        var version = AppVersion.Parse(informational);

        Assert.Equal("0.1.0", version.Number);
        Assert.Null(version.Commit);
        Assert.Equal("v0.1.0", version.Display);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Parse_Nothing_IsZero(string? informational)
    {
        Assert.Equal("v0.0.0", AppVersion.Parse(informational).Display);
    }

    [Fact]
    public void Current_HasTheBuildsNumber()
    {
        Assert.StartsWith("0.1.", AppVersion.Current.Number);
    }

    [Fact]
    public async Task Healthz_ReportsTheVersion()
    {
        var client = factory.CreateClient();

        var body = await client.GetStringAsync("/healthz");

        Assert.Contains(
            $"\"version\":\"{AppVersion.Current.Number}\"",
            body);
    }

    [Fact]
    public async Task EveryPage_ShowsTheVersionInTheCorner()
    {
        using var host = new WebUiHost();

        var response = await host.GetAsync(
            OwnerAuthentication.SignedOutPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(
            await response.Content.ReadAsStringAsync());
        Assert.Contains("class=\"version\"", html);
        Assert.Contains(AppVersion.Current.Display, html);
    }

    [Fact]
    public async Task EveryPage_CarriesAHiddenUpdateNotice()
    {
        using var host = new WebUiHost();

        var response = await host.GetAsync(
            OwnerAuthentication.SignedOutPath);

        var html = WebUtility.HtmlDecode(
            await response.Content.ReadAsStringAsync());
        Assert.Contains("id=\"update-notice\"", html);
        Assert.Contains(
            $"data-version=\"{AppVersion.Current.Number}\"",
            html);
        Assert.Contains("data-permanent", html);
        Assert.Matches("id=\"update-notice\"[^>]*hidden", html);
        Assert.Contains("version-check", html);
    }
}
