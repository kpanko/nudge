using System.Text.Json;
using ModelContextProtocol;
using Nudge.Web.Api;

namespace Nudge.Web.Mcp;

/// <summary>
/// Carries out the tools' writes through <see cref="WriteRunner"/>,
/// with the work, method, path and body of the matching REST call, so
/// that a write made through MCP is checked, logged, undone and made
/// idempotent exactly as the API's are. Each write has a fresh key,
/// as DECISIONS.md (2026-11-15) asks of the MCP server, and is
/// recorded as made by the request's API token.
/// </summary>
public sealed class McpWrites(
    IServiceScopeFactory scopes,
    IHttpContextAccessor accessor,
    ChangeSource source,
    ILogger<McpWrites> logger)
{
    /// <summary>What each key starts with, so that a write made
    /// through MCP can be told apart in the idempotency records.
    /// </summary>
    public const string KeyPrefix = "mcp-";

    /// <summary>Runs one write; refused, it throws an error result
    /// for the client, with the reason in words.</summary>
    /// <param name="named">The properties of
    /// <paramref name="body"/> that are given, in JSON.</param>
    /// <param name="description">Recorded with the change: the REST
    /// endpoint's.</param>
    /// <returns>The data the write answers with, as it left
    /// it.</returns>
    /// <exception cref="McpException">The write was refused; nothing
    /// was kept.</exception>
    public async Task<TData?> RunAsync<TBody, TData>(
        string method,
        string path,
        TBody body,
        IReadOnlyCollection<string> named,
        RouteValueDictionary route,
        string description,
        Func<Write<TBody>, Task<WriteOutcome<TData>>> work)
    {
        var user = accessor.HttpContext?.User
            ?? throw new InvalidOperationException(
                "An MCP write was reached outside a request.");
        var present = named.ToHashSet(StringComparer.Ordinal);
        var sent = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                body,
                present = present.Order(StringComparer.Ordinal).ToList(),
            },
            JsonSetup.Options);

        WriteOutcome<TData>? outcome = null;
        await using var scope = scopes.CreateAsyncScope();
        var runner = scope.ServiceProvider.GetRequiredService<WriteRunner>();
        try
        {
            await runner.ExecuteAsync(
                new WriteRequest<TBody>(
                    source.For(user),
                    description,
                    body,
                    present,
                    route,
                    DryRun: false,
                    KeyPrefix + Guid.NewGuid().ToString("N"),
                    method,
                    path,
                    WriteRunner.Fingerprint(method, path, sent)),
                async write => outcome = await work(write),
                accessor.HttpContext?.RequestAborted ?? default);
        }
        catch (ApiProblem problem)
        {
            if (problem.Cause is not null)
            {
                // The method and path only: the problem can name a
                // title.
                logger.LogWarning(
                    problem.Cause,
                    "{Method} {Path} through MCP was refused",
                    method,
                    path);
            }

            throw new McpException("Error: " + Message(problem));
        }

        // The key is new, so the write was carried out, not replayed,
        // and the work ran.
        return outcome!.Data();
    }

    /// <summary>A refusal in words: what was wrong with each field,
    /// or the detail, or the title.</summary>
    public static string Message(ApiProblem problem)
    {
        if (problem.Errors is { Count: > 0 } errors)
        {
            return string.Join(
                " ",
                errors.SelectMany(
                    error => error.Value.Select(
                        message => $"{error.Key}: {message}")));
        }

        return problem.Detail ?? problem.Title;
    }
}
