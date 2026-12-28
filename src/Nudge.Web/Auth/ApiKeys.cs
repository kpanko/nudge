using Microsoft.EntityFrameworkCore;
using Nudge.Web.Data;

namespace Nudge.Web.Auth;

/// <summary>An API token the owner made for a program, as the API
/// keys page lists it.</summary>
/// <param name="Id">The token's id, to revoke it by.</param>
/// <param name="Name">Its name, as the change log shows it.</param>
/// <param name="CreatedAt">When it was made.</param>
/// <param name="RevokedAt">When it was revoked; null while it is
/// active.</param>
/// <param name="LastChangeAt">When a change was last made with it;
/// null if none was. Reading leaves no trace.</param>
public sealed record ApiKey(
    Guid Id,
    string Name,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RevokedAt,
    DateTimeOffset? LastChangeAt);

/// <summary>
/// The API tokens the owner makes for programs, on the web's API keys
/// page or with the <c>token</c> command line. A phone's token is made
/// by its sign-in and is not one of these: the Phones page has those
/// (see <see cref="PhoneTokens"/>).
/// </summary>
public static class ApiKeys
{
    /// <summary>Every key, revoked ones included, oldest first.
    /// </summary>
    public static async Task<List<ApiKey>> ListAsync(
        NudgeDbContext db,
        CancellationToken cancellationToken = default)
    {
        var tokens = await ApiTokens.ListAsync(db, cancellationToken);
        var latest = db.Changes
            .Where(change => change.Source.StartsWith("api:"))
            .GroupBy(change => change.Source)
            .Select(group => group.Max(change => change.Id));
        var changed = await db.Changes
            .AsNoTracking()
            .Where(change => latest.Contains(change.Id))
            .Select(change => new { change.Source, change.At })
            .ToDictionaryAsync(
                change => change.Source,
                change => change.At,
                StringComparer.Ordinal,
                cancellationToken);
        return tokens
            .Where(token => !PhoneTokens.IsPhoneToken(token.Name))
            .Select(
                token => new ApiKey(
                    token.Id,
                    token.Name,
                    token.CreatedAt,
                    token.RevokedAt,
                    changed.TryGetValue($"api:{token.Name}", out var at)
                        ? at
                        : null))
            .ToList();
    }

    /// <summary>Makes a key; see <see cref="ApiTokens.CreateAsync"/>.
    /// A name a phone sign-in could make is refused, so that the
    /// Phones page lists only phones.</summary>
    /// <exception cref="TokenException">The name is not allowed, or
    /// is taken.</exception>
    public static Task<(string Token, ApiToken Row)> CreateAsync(
        NudgeDbContext db,
        string name,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (PhoneTokens.IsPhoneToken(name))
        {
            throw new TokenException(
                $"{name} is named as a phone sign-in names its token."
                + " Choose another name.");
        }

        return ApiTokens.CreateAsync(db, name, now, cancellationToken);
    }

    /// <summary>Revokes the active key with this id. Returns false if
    /// there is none (already revoked, or a phone's token).</summary>
    public static async Task<bool> RevokeAsync(
        NudgeDbContext db,
        Guid id,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        // Tracked, so that the revoking below works on this same row
        // even if another request revokes it in between.
        var row = await db.ApiTokens
            .SingleOrDefaultAsync(token => token.Id == id, cancellationToken);
        if (row is not { RevokedAt: null }
            || PhoneTokens.IsPhoneToken(row.Name))
        {
            return false;
        }

        await ApiTokens.RevokeAsync(
            db,
            id.ToString(),
            now,
            cancellationToken);
        return true;
    }
}
