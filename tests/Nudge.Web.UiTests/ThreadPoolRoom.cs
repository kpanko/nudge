using System.Runtime.CompilerServices;

namespace Nudge.Web.UiTests;

/// <summary>
/// Makes room in the thread pool for the threads that Playwright
/// keeps. On Windows each <c>Playwright.CreateAsync()</c> blocks two
/// pool threads until it is disposed, reading from its driver's
/// pipes. xUnit runs as many tests at once as there are processors,
/// each with a Playwright of its own, so twice that many threads are
/// blocked, while the pool makes only one per processor on demand
/// and adds the rest slowly. The apps under test run in this process
/// on the same pool: without the room their requests, writes and
/// timers wait for a thread, for up to 40 seconds as measured, and
/// tests time out on an app that is only waiting its turn.
/// </summary>
internal static class ThreadPoolRoom
{
    private const int ThreadsPerPlaywright = 2;

    [ModuleInitializer]
    internal static void Make()
    {
        ThreadPool.GetMinThreads(out var workers, out var completion);
        ThreadPool.SetMinThreads(
            workers + (ThreadsPerPlaywright * Environment.ProcessorCount),
            completion);
    }
}
