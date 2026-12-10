using System.Net;
using System.Text;
using Nudge.Web.Mcp;
using Nudge.Web.Tests.Ui;

namespace Nudge.Web.Tests.Mcp;

/// <summary>
/// The owner signed in to the web UI cannot reach the MCP server
/// with the sign-in cookie: a page elsewhere that the owner's browser
/// opens must not be able to call the tools.
/// </summary>
public sealed class McpCookieTests : IDisposable
{
    private readonly WebUiHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
    }

    [Fact]
    public async Task TheOwnersCookie_IsNotEnough()
    {
        await _host.SignInAsync();
        Assert.Equal(
            HttpStatusCode.OK,
            (await _host.GetAsync("/")).StatusCode);

        var reply = await _host.SendAsync(
            HttpMethod.Post,
            McpSetup.Path,
            new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""",
                Encoding.UTF8,
                "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, reply.StatusCode);
    }
}
