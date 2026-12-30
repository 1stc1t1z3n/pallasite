using Pallasite.API;
using Pallasite.Cache;
using Pallasite.Caching;
using Pallasite.Networking;

namespace Pallasite.Game;

public static class SessionKeys
{
    /// <summary>
    /// The client answers a <c>Warp</c> by reconnecting with the same key that <c>TokenLogin</c> consumed, right away
    /// and before the old connection's close has run. Issue it again before sending the Warp: 30 s, single use.
    /// The key also says which character warps and whether he rode: only the entry made with it is an arrival.
    /// It opens the door of <paramref name="channel"/> alone (0: of any).
    /// </summary>
    public static async Task ReissueSessionKeyForWarpAsync(this ICacheManager cacheManager, IGameConnection connection, uint characterId = 0,
        bool riding = false, bool invisible = false, long? loss = null, int channel = 0)
    {
        ArgumentNullException.ThrowIfNull(cacheManager);
        ArgumentNullException.ThrowIfNull(connection);
        connection.WarpPending = true;
        if (connection.AccountId is not { } accountId || connection.SessionKey == 0)
        {
            return;
        }

        await cacheManager.Server.SetAsync($"token-given:{connection.SessionKey}", connection.Username, ExpiresIn.TenMinutes);
        var key = $"token:{connection.SessionKey}";
        // with its TTL in one command: a crash in between left a reusable key forever
        await cacheManager.Server.SetAsync(key, new Token
        {
            Username = connection.Username, AccountId = accountId, Ip = connection.RemoteIpAddress.ToString(),
            Language = connection.Locale, Warp = true, WarpCharacter = characterId, WarpRiding = riding, WarpInvisible = invisible, WarpLoss = loss,
            WarpChannel = channel,
        }, ExpiresIn.ThirtySeconds);
    }

    /// <summary>
    /// The session lasts as long as its connection: a pong renews the account key (and the owner key) for <paramref name="lifetime"/>, which is longer
    /// than the server waits before it closes a silent connection, so a few pings that come late lose nothing. A key that is gone is put back, in one
    /// step with the check that no other session has taken it, both keys in one script. A connection that is closing, or whose warp is pending
    /// (its keys are the next core's), renews nothing: a pong in flight must not put a key back after the close. Result: 0 another session of the
    /// account holds the key (this connection is the older one), 1 renewed, 2 the key was gone and is back, 3 nothing to renew
    /// </summary>
    internal static async Task<long> RenewSessionAsync(this ICacheManager cacheManager, IGameConnection connection, TimeSpan lifetime)
    {
        ArgumentNullException.ThrowIfNull(cacheManager);
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.AccountId is not { } accountId || connection.SessionKey == 0 || connection.WarpPending ||
            connection is Pallasite.Core.Networking.Connection { IsClosed: true }) return 3;
        var owner = SessionManager.Owner(connection.Server, connection.SessionKey);
        var result = await cacheManager.Shared.RenewOrRestoreAsync($"account:token:{accountId}", connection.SessionKey, lifetime,
            SessionManager.OwnerKey(accountId), owner);
        if (result == 2 && connection is Pallasite.Core.Networking.Connection { IsClosed: true })
        {
            // the connection closed while the key was being put back, after its end took the keys: they go again, by value
            await cacheManager.Shared.DelIfEqualsAsync($"account:token:{accountId}", connection.SessionKey, SessionManager.OwnerKey(accountId), owner);
            return 3;
        }

        return result;
    }

    /// <summary>
    /// The account key is what makes auth answer ALREADY, on every core, and the pongs keep it alive, for
    /// <see cref="NetworkingConstants.PingIntervalInSeconds"/> + 1 s each. While a player leaves, its save may take
    /// longer than that without a pong: the key is kept until the save ended and the session is closed (or goes on in
    /// the character selection, where the pongs take over again). During a warp the pongs still come: each renews this
    /// hold.
    /// </summary>
    internal static async Task HoldSessionDuringSaveAsync(this ICacheManager cacheManager, IGameConnection connection)
    {
        if (connection.AccountId is not { } accountId || connection.SessionKey == 0)
        {
            return;
        }

        // ponytail: without pongs, a save longer than this (database down) lets the key expire, and a core that dies while
        // saving locks the account for as long; a renewing lease if either ever matters
        // compare-and-expire in one step: a key that expired and was issued again for a new login is not ours
        await cacheManager.Shared.ExpireIfEqualsAsync($"account:token:{accountId}", connection.SessionKey,
            ExpiresIn.FiveMinutes);
        await cacheManager.Shared.ExpireIfEqualsAsync(SessionManager.OwnerKey(accountId),
            SessionManager.Owner(connection.Server, connection.SessionKey), ExpiresIn.FiveMinutes);
    }
}
