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
/// phones and are left alone here. A phone's token is told by its
/// whole name, as <see cref="PhoneSignIn.TokenName"/> makes it, not
/// by the prefix alone, which a name made by hand can share.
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
        tokens = tokens.Where(row => IsPhoneToken(row.Name)).ToList();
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

    /// <summary>What a phone that has been signed out called itself,
    /// or null if this token id is not one's.</summary>
    public static async Task<string?> SignedOutAsync(
        NudgeDbContext db,
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var row = await db.ApiTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(
                token => token.Id == id && token.RevokedAt != null,
                cancellationToken);
        if (row is null || !IsPhoneToken(row.Name))
        {
            return null;
        }

        return LabelOf(row.Name) is { Length: > 0 } label
            ? label
            : "a phone";
    }

    /// <summary>Whether a token's name is one a phone sign-in
    /// made.</summary>
    public static bool IsPhoneToken(string tokenName)
    {
        return Match(tokenName).Success;
    }

    /// <summary>The phone's name as its token's name holds it, with
    /// spaces for the dashes; empty if the phone sent none.</summary>
    public static string LabelOf(string tokenName)
    {
        var match = Match(tokenName);
        return match.Success
            ? match.Groups["label"].Value.Replace('-', ' ')
            : "";
    }

    private static Match Match(string tokenName)
    {
        return tokenName.StartsWith(
                PhoneSignIn.TokenNamePrefix,
                StringComparison.Ordinal)
            ? NameEndPattern()
                .Match(tokenName[PhoneSignIn.TokenNamePrefix.Length..])
            : System.Text.RegularExpressions.Match.Empty;
    }

    /// <summary>The active phone token this is, tracked, or null if
    /// it is not one (or was signed out meanwhile).</summary>
    public static async Task<ApiToken?> FindAsync(
        NudgeDbContext db,
        string token,
        CancellationToken cancellationToken = default)
    {
        var found = await ApiTokens.FindActiveAsync(
            db,
            token,
            cancellationToken);
        if (found is not { } active || !IsPhoneToken(active.Name))
        {
            return null;
        }

        var row = await db.ApiTokens.FindAsync([active.Id], cancellationToken);
        return row is { RevokedAt: null } ? row : null;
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
        if (row is null || !IsPhoneToken(row.Name))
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
