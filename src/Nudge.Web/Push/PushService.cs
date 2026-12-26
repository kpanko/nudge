namespace Nudge.Web.Push;

/// <summary>
/// Runs <see cref="PushWork"/> in the background while push is set
/// up: looks for new changes every <see cref="SyncEvery"/> and for
/// unconfirmed reminders every <see cref="BackupEvery"/>. Looking
/// at the change log, rather than being told of each save, catches
/// every way a change is made: the web UI, the API, MCP, an import
/// and an undo. Only a reminder answered on the web, which is not a
/// change, is told by <see cref="PushSignal"/>. Fly stops the machine when it has had no requests
/// for a few minutes, and the loop with it: any change comes in a
/// request, so its push still goes, but a backup push waits for the
/// next request, such as a phone's hourly sync.
/// </summary>
public sealed class PushService(
    IServiceScopeFactory scopes,
    PushSignal signal,
    ILogger<PushService> log) : BackgroundService
{
    public static readonly TimeSpan SyncEvery = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan BackupEvery = TimeSpan.FromMinutes(1);

    /// <summary>The last change when the app started, if it could
    /// be read then.</summary>
    private long? _atStart;

    /// <summary>
    /// Reads where to start before the app takes requests, since
    /// the request that woke the machine may itself be a change.
    /// </summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _atStart = await RunAsync(
                (work, ct) => work.LastChangeAsync(ct),
                cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Tried again in the background.
            log.LogWarning(e, "Push: the change log could not be read.");
        }

        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        // Where to start: the change log as it stands, so nothing
        // from before the start is pushed. Tried until it works.
        var seen = _atStart ?? 0;
        var wait = TimeSpan.FromSeconds(5);
        while (_atStart is null)
        {
            try
            {
                seen = await RunAsync(
                    (work, ct) => work.LastChangeAsync(ct),
                    stopping);
                break;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                log.LogWarning(e, "Push: the change log could not be read.");
                try
                {
                    await Task.Delay(wait, stopping);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                wait = TimeSpan.FromSeconds(
                    Math.Min(wait.TotalSeconds * 2, 300));
            }
        }

        var nextBackup = DateTimeOffset.MinValue;
        using var timer = new PeriodicTimer(SyncEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(stopping))
            {
                // Taken before the look: one asked for during it may
                // be too late for its push, and waits for the next.
                var asked = signal.Take();
                try
                {
                    var last = seen;
                    seen = await RunAsync(
                        (work, ct) => work.SyncIfChangedAsync(last, ct),
                        stopping);
                    // One push does for both.
                    if (asked && seen == last)
                    {
                        await RunAsync(
                            async (work, ct) =>
                            {
                                await work.SyncAsync(ct);
                                return true;
                            },
                            stopping);
                    }

                    asked = false;
                    if (DateTimeOffset.UtcNow >= nextBackup)
                    {
                        nextBackup = DateTimeOffset.UtcNow + BackupEvery;
                        await RunAsync(
                            (work, ct) => work.BackupAsync(ct),
                            stopping);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Tried again at the next tick.
                    if (asked)
                    {
                        signal.Ask();
                    }

                    log.LogWarning(e, "Push: a round failed.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private async Task<T> RunAsync<T>(
        Func<PushWork, CancellationToken, Task<T>> step,
        CancellationToken stopping)
    {
        using var scope = scopes.CreateScope();
        return await step(
            scope.ServiceProvider.GetRequiredService<PushWork>(),
            stopping);
    }
}

/// <summary>Where push is put together.</summary>
public static class PushSetup
{
    /// <summary>
    /// Registers push if <see cref="PushSettings"/> are given:
    /// the sender, the work and the background service. Without
    /// them nothing runs and GET /api/push/config answers 404.
    /// </summary>
    public static IServiceCollection AddNudgePush(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<PushSignal>();
        var settings = PushSettings.From(configuration, out var problem);
        services.AddSingleton(new PushStatus(settings is not null, problem));
        if (settings is null)
        {
            return services;
        }

        services.AddSingleton(settings);
        // One sender for the app's life, so its access token is
        // kept between pushes; connections are renewed now and then
        // so a change of Google's addresses is picked up.
        services.AddSingleton<IPushSender>(
            provider => new FcmSender(
                new HttpClient(
                    new SocketsHttpHandler
                    {
                        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                    })
                {
                    Timeout = TimeSpan.FromSeconds(20),
                },
                settings,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<FcmSender>>()));
        services.AddScoped<PushWork>();
        services.AddHostedService<PushService>();
        return services;
    }
}

/// <summary>Whether push is on, and if it is meant to be but is
/// not, why.</summary>
public sealed record PushStatus(bool On, string? Problem);
