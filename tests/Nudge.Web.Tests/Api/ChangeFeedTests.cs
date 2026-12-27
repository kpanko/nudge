using Microsoft.Extensions.DependencyInjection;
using Nudge.Web.Api;

namespace Nudge.Web.Tests.Api;

/// <summary>
/// The pages open in a browser are told of every write that changed
/// something, once, whichever endpoint made it, after it can be read;
/// and of nothing else.
/// </summary>
public sealed class ChangeFeedTests : IDisposable
{
    private readonly Api _api = new();

    public static IEnumerable<object[]> Names => WriteCatalog.Names;

    public void Dispose()
    {
        _api.Dispose();
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Write_IsToldOnce_AfterItIsCommitted(string name)
    {
        var request = await WriteCatalog.Named(name).Arrange(_api);
        var before = _api.Count("Changes");
        var seen = new List<long>();
        _api.Services.GetRequiredService<ChangeFeed>().Changed +=
            () => seen.Add(_api.Count("Changes"));

        await _api.SendAsync(request, "dry-run-key", dryRun: true);
        Assert.Empty(seen);

        // Counted over another connection, so only once committed.
        var reply = await _api.SendAsync(request, "key-1");
        Assert.False(reply.Replayed);
        Assert.Equal(before + 1, Assert.Single(seen));

        // Answered from the record: nothing changed.
        Assert.True((await _api.SendAsync(request, "key-1")).Replayed);
        Assert.Single(seen);
    }

    [Fact]
    public async Task RefusedWrite_IsNotTold()
    {
        var told = 0;
        _api.Services.GetRequiredService<ChangeFeed>().Changed +=
            () => told++;

        await _api.SendAsync("POST", "/api/items", """{"title":""}""");

        Assert.Equal(0, told);
    }

    [Fact]
    public async Task FailingListener_StopsNeitherTheWriteNorTheOthers()
    {
        var told = 0;
        var feed = _api.Services.GetRequiredService<ChangeFeed>();
        feed.Changed += () => throw new InvalidOperationException("Gone");
        feed.Changed += () => told++;

        await _api.CreateItemAsync("""{"title":"Post a card"}""");

        Assert.Equal(1, told);
        Assert.Equal(1, _api.Count("Changes"));
    }
}
