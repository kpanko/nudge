using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Nudge.Web.Data;

namespace Nudge.Web.Auth;

/// <summary>A phone that is signed in: an active token made by
/// <see cref="PhoneSignIn"/>.</summary>
/// <param name="Id">The token's id, to sign the phone out by.</param>
/// <param name="Name">The token's name, as the change log shows it.
/// </param>
/// <param name="Label">What the phone called itself when it signed
/// in; empty if it said nothing.</param>
/// <param name="SignedInAt">When it signed in.</param>
/// <param name="TakesPushes">Whether it has left a push token.
/// </param>
public sealed record SignedInPhone(
    Guid Id,
    string Name,
    string Label,
    DateTimeOffset SignedInAt,
    bool TakesPushes);

/// <summary>
/// The phones signed in with Google, and signing one out. Any number
/// of phones can be signed in at once, each with a token of its own;
/// tokens made by hand with the <c>token</c> command line are not
/// phones and are left alone here.
/// </summary>
public static partial class PhoneTokens
{
    /// <summary>The signed-in phones, the first to sign in first.
    /// </summary>
    public static async Task<List<SignedInPhone>> ListAsync(
        NudgeDbContext db,
        CancellationToken cancellationToken = default)
    {
        var tokens = await db.ApiTokens
            .AsNoTracking()
            .Where(
                row => row.Name.StartsWith(PhoneSignIn.TokenNamePrefix)
                    && row.RevokedAt == null)
            .ToListAsync(cancellationToken);
        var pushes = await db.PushDevices
            .AsNoTracking()
            .Select(device => device.Device)
            .ToListAsync(cancellationToken);
        var pushing = pushes.ToHashSet(StringComparer.Ordinal);
        return tokens
            .OrderBy(row => row.CreatedAt)
            .ThenBy(row => row.Id)
            .Select(
                row => new SignedInPhone(
                    row.Id,
                    row.Name,
                    LabelOf(row.Name),
                    row.CreatedAt,
                    pushing.Contains(row.Name)))
            .ToList();
    }

    /// <summary>The phone's name as its token's name holds it, with
    /// spaces for the dashes; empty if the phone sent none.</summary>
    public static string LabelOf(string tokenName)
    {
        if (!tokenName.StartsWith(
                PhoneSignIn.TokenNamePrefix,
                StringComparison.Ordinal))
        {
            return "";
        }

        var match = NameEndPattern()
            .Match(tokenName[PhoneSignIn.TokenNamePrefix.Length..]);
        return match.Success
            ? match.Groups["label"].Value.Replace('-', ' ')
            : "";
    }

    /// <summary>The active phone token this is, tracked, or null if
    /// it is not one.</summary>
    public static async Task<ApiToken?> FindAsync(
        NudgeDbContext db,
        string token,
        CancellationToken cancellationToken = default)
    {
        var found = await ApiTokens.FindActiveAsync(
            db,
            token,
            cancellationToken);
        return found is { } active
            && active.Name.StartsWith(
                PhoneSignIn.TokenNamePrefix,
                StringComparison.Ordinal)
                ? await db.ApiTokens.FindAsync([active.Id], cancellationToken)
                : null;
    }

    /// <summary>Signs out the signed-in phone with this token id.
    /// Returns false if there is none (already signed out, or not a
    /// phone's token).</summary>
    public static async Task<bool> SignOutAsync(
        NudgeDbContext db,
        Guid id,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var row = await db.ApiTokens.SingleOrDefaultAsync(
            token => token.Id == id && token.RevokedAt == null,
            cancellationToken);
        if (row is null
            || !row.Name.StartsWith(
                PhoneSignIn.TokenNamePrefix,
                StringComparison.Ordinal))
        {
            return false;
        }

        await SignOutAsync(db, row, now, save: true, cancellationToken);
        return true;
    }

    /// <summary>Revokes a phone's token and forgets its push token,
    /// so the server stops pushing to a phone that cannot sync.
    /// </summary>
    internal static async Task SignOutAsync(
        NudgeDbContext db,
        ApiToken row,
        DateTimeOffset now,
        bool save,
        CancellationToken cancellationToken)
    {
        row.Revoke(now);
        var push = await db.PushDevices.FindAsync([row.Name], cancellationToken);
        if (push is not null)
        {
            db.PushDevices.Remove(push);
        }

        if (save)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    // What follows the label: the time and the random end that
    // PhoneSignIn.TokenName adds.
    [GeneratedRegex(
        @"^(?:(?<label>[A-Za-z0-9-]+)-)?\d{8}-\d{6}-[0-9a-f]{6}\z")]
    private static partial Regex NameEndPattern();
}
