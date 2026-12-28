using Pallasite.API.Game.Types;
using System.Collections.Concurrent;
using System.Net;
using System.Runtime.Serialization;
using EnumsNET;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.PluginTypes;
using Pallasite.Auth.Packets;
using Pallasite.Auth.Persistence;
using Pallasite.Cache;
using Pallasite.Caching;
using Pallasite.Core.Networking;
using Pallasite.Core.Utils;
using Microsoft.Extensions.Options;

namespace Pallasite.Auth.PacketHandlers;

public enum LoginFailedBecause
{
    /// <summary>
    /// Invalid credentials
    /// </summary>
    [EnumMember(Value = "WRONGPWD")] INVALID_CREDENTIALS,

    /// <summary>
    /// Account is already logged in
    /// </summary>
    [EnumMember(Value = "ALREADY")] ALREADY_LOGGED_IN,

    /// <summary>
    /// Too many logins wait for their password check (<see cref="PasswordChecks"/>): try again shortly
    /// </summary>
    [EnumMember(Value = "FULL")] FULL,

    /// <summary>
    /// S2-09: too many wrong logins from this IP or for this account. The original has no such lock; this is its
    /// nearest message, the client's blocked account message ("A tua conta está bloqueada."). Also what an account
    /// with a suspension or a ban in force gets (S2-50), only after the password was right
    /// </summary>
    [EnumMember(Value = "BLOCK")] LOCKED,

    /// <summary>The account's email is not confirmed yet. Only after the right password</summary>
    [EnumMember(Value = "NOMAIL")] EMAIL_NOT_CONFIRMED,

    /// <summary>The account waits to be deleted. Only after the right password</summary>
    [EnumMember(Value = "DELETE")] DELETION_PENDING,
}

[PacketPhase(EPhase.AUTH)]
public class LoginRequestHandler : IAuthPacketHandler<LoginRequest>
{
    private readonly IAccountRepository _accountRepository;
    private readonly ILogger<LoginRequestHandler> _logger;
    private readonly ICacheManager _cacheManager;
    private readonly IOptionsMonitor<HostingOptions> _hosting;
    private readonly ISanctionService _sanctions;
    private readonly AccountLoginRecorder? _logins;
    private readonly PasswordChecks _checks;
    private readonly PasswordRehash? _rehash;
    private readonly SlowLogins _slow;

    /// <summary>
    /// One close of the session in the game per account in this time: two people with the same account taking turns
    /// load the database at most once in it, and a login meanwhile waits for the session that closes or gets ALREADY
    /// </summary>
    internal static readonly TimeSpan TakeOverEvery = TimeSpan.FromSeconds(30);

    private static readonly ConcurrentDictionary<IPAddress, int> Waiting = new();

    /// <summary>Whether <paramref name="ip"/> has an entry: only while one of its logins waits</summary>
    internal static bool IsKept(IPAddress ip) => Waiting.ContainsKey(ip);

    /// <summary>How many logins of <paramref name="ip"/> wait for a session to end</summary>
    internal static int WaitingOf(IPAddress ip) => Waiting.GetValueOrDefault(ip);

    public LoginRequestHandler(IAccountRepository accountRepository, ILogger<LoginRequestHandler> logger,
        ICacheManager cacheManager, IOptionsMonitor<HostingOptions> hosting, ISanctionService sanctions,
        PasswordChecks checks, AccountLoginRecorder? logins = null, PasswordRehash? rehash = null, SlowLogins? slow = null)
    {
        _slow = slow ?? new SlowLogins(logger);
        _rehash = rehash;
        _checks = checks;
        _logins = logins;
        _accountRepository = accountRepository;
        _logger = logger;
        _cacheManager = cacheManager;
        _hosting = hosting;
        _sanctions = sanctions;
    }

    public async Task ExecuteAsync(AuthPacketContext<LoginRequest> ctx, CancellationToken token = default)
    {
        long read = _slow.Now, asked = 0, begun = 0, done = 0;
        Step(ctx, LoginStep.Read);
        try
        {
            var limits = _hosting.Get(HostingOptions.MODE_AUTH);
            var ipKey = LoginFailures.IpKey(ctx.Connection.RemoteIpAddress);
            var ipFailures = await LoginFailures.FailuresAsync(_cacheManager.Shared, ipKey, limits.MaxLoginFailuresPerIp);
            if (limits.MaxLoginFailuresPerIp > 0 && ipFailures >= limits.MaxLoginFailuresPerIp)
            {
                Refuse(ctx, limits);
                return;
            }

            var account = await _accountRepository.FindByNameAsync(ctx.Packet.Username);
            var accountKey = account is null ? LoginFailures.NameKey(ctx.Packet.Username) : LoginFailures.AccountKey(account.Id);
            // A locked account still lets in an IP without failures (when they are counted per IP): its owner gets in
            // from where nobody guessed, and a guess from a new IP counts there, so that IP is refused from then on. A
            // distributed attack keeps one guess per IP per lock, and cannot keep the owner out.
            if (limits.MaxLoginFailuresPerAccount > 0 &&
                (ipFailures > 0 || limits.MaxLoginFailuresPerIp <= 0) &&
                await LoginFailures.FailuresAsync(_cacheManager.Shared, accountKey, limits.MaxLoginFailuresPerAccount) >=
                limits.MaxLoginFailuresPerAccount)
            {
                Refuse(ctx, limits);
                return;
            }

            // One way for a name with and without an account, so that both take the same work
            var valid = false;
            try
            {
                asked = _slow.Now;
                Step(ctx, LoginStep.TurnAsked);
                if (!await HadItsTurnAsync(ctx, ipKey, () =>
                    {
                        begun = _slow.Now;
                        Step(ctx, LoginStep.CheckBegun);
                        valid = BCrypt.Net.BCrypt.Verify(ctx.Packet.Password, account?.Password ?? PasswordHasher.NobodysHash);
                        done = _slow.Now;
                        Step(ctx, LoginStep.CheckDone);
                    })) return;
            }
            catch (Exception e)
            {
                _logger.LogWarning("Failed to verify password for account {Username}: {Message}", ctx.Packet.Username,
                    e.Message);
                valid = false;
            }

            if (account is null)
            {
                _logger.LogDebug("Account {Username} not found", ctx.Packet.Username);
                await FailAsync(ctx, limits, ipKey, accountKey);
                return;
            }

            // A wrong password stops here: it also went on to the ALREADY check below, and its second try dropped the
            // session in the game, so anyone who knew a username could kick that player
            if (!valid)
            {
                _logger.LogDebug("Wrong password supplied for account {Username}", ctx.Packet.Username);
                _logins?.Record(account.Id, false); // the answer does not wait for the record
                await FailAsync(ctx, limits, ipKey, accountKey);
                return;
            }

            _rehash?.Later(account.Id, account.Password, ctx.Packet.Password);

            // The right password clears the account's failures; not the IP's, or logging into one's own account
            // between tries would reset them
            if (limits.MaxLoginFailuresPerAccount > 0)
            {
                await _cacheManager.Shared.DelAsync(accountKey);
            }

            // Check account status stored in the database
            var status = account.AccountStatus.AllowLogin ? "" : account.AccountStatus.ClientStatus;

            // A suspension or a ban in force (S2-50): the same message as a locked account, and not the reason: it goes to
            // whoever proved the password, and the client has no place for it
            if (string.IsNullOrWhiteSpace(status) && await _sanctions.GetLoginBlockAsync(account.Id, token) is not null)
            {
                status = LoginFailedBecause.LOCKED.AsString(EnumFormat.EnumMemberValue)!;
            }

            // An account made on the site enters the game only after its email is confirmed, and one whose owner asked to delete it does not
            // enter while it waits (ADR-007)
            if (string.IsNullOrWhiteSpace(status) && !account.EmailConfirmed)
            {
                status = LoginFailedBecause.EMAIL_NOT_CONFIRMED.AsString(EnumFormat.EnumMemberValue)!;
            }

            if (string.IsNullOrWhiteSpace(status) && account.DeletionDueAt is not null)
            {
                status = LoginFailedBecause.DELETION_PENDING.AsString(EnumFormat.EnumMemberValue)!;
            }

            // Already in the game (or its session is closing): the right password closes that session and waits for it
            var replaced = false;
            if (string.IsNullOrWhiteSpace(status) && await CheckExistingConnectionOfAsync(account))
            {
                replaced = await TakeOverAsync(ctx, account, limits, token);
                if (!replaced) status = LoginFailedBecause.ALREADY_LOGGED_IN.AsString(EnumFormat.EnumMemberValue)!;
            }

            // If the status is not empty send a failed login response to the client
            if (!string.IsNullOrWhiteSpace(status))
            {
                ctx.Connection.Send(new LoginFailed { Status = status });

                return;
            }

            _logins?.Record(account.Id, true);

            // Generate authentication token
            var authToken = CoreRandom.GenerateUInt32();

            // Store the auth token and relate the account to it, each with its TTL in one command: no core wipes these
            // at start any more, so a crash between a SET and its EXPIRE left the account in ALREADY forever and the
            // token reusable
            await _cacheManager.Server.SetAsync($"token:{authToken}",
                new Token
                {
                    Username = account.Username, AccountId = account.Id, Ip = ctx.Connection.RemoteIpAddress.ToString(),
                    Language = account.Language, ReplacedSession = replaced,
                }, ExpiresIn.ThirtySeconds);
            // only if no other login took the account meanwhile (two that waited for the same close wake together)
            if (!await _cacheManager.Shared.SetIfAbsentAsync($"account:token:{account.Id}", authToken, ExpiresIn.ThirtySeconds))
            {
                await _cacheManager.Server.DelAsync($"token:{authToken}");
                ctx.Connection.Send(new LoginFailed
                {
                    Status = LoginFailedBecause.ALREADY_LOGGED_IN.AsString(EnumFormat.EnumMemberValue)!
                });
                return;
            }

            // a token that reaches the game after its time is a slow login, not a guess: this says which were really given
            await _cacheManager.Server.SetAsync($"token-given:{authToken}", account.Username, ExpiresIn.TenMinutes);

            // Send the auth token to the client and let it connect to our game server
            ctx.Connection.Send(new LoginSuccess { Key = authToken, Result = 1 });
            (ctx.Connection as Pallasite.Core.Networking.Connection)?.NoteLogin(); // the interface is the API of the plugins: not changed for this
        }
        finally
        {
            Step(ctx, LoginStep.Ended);
            _slow.Ended(read, asked, begun, done);
        }
    }

    private void Step(AuthPacketContext<LoginRequest> ctx, LoginStep step) => _slow.Watch?.Invoke(ctx.Packet.Username, step);

    /// <summary>
    /// The password work of this login, in its turn (<see cref="PasswordChecks"/>). False: it was not done and the login
    /// ends here, answered FULL (the client's "server is full" answer) when the queue has no place; nothing is counted
    /// </summary>
    private async Task<bool> HadItsTurnAsync(AuthPacketContext<LoginRequest> ctx, string ipKey, Action check)
    {
        var turn = await _checks.RunAsync(check, ipKey, () => ctx.Connection is Pallasite.Core.Networking.Connection { IsGone: true });
        if (turn == PasswordTurn.Full)
        {
            ctx.Connection.Send(new LoginFailed { Status = LoginFailedBecause.FULL.AsString(EnumFormat.EnumMemberValue)! });
        }

        return turn == PasswordTurn.Done;
    }

    /// <summary>S2-09: a wrong password or an unknown account, counted on the IP, the account and the connection</summary>
    private async Task FailAsync(AuthPacketContext<LoginRequest> ctx, HostingOptions limits, string ipKey,
        string accountKey)
    {
        if (await LoginFailures.CountAsync(_cacheManager.Shared, ipKey, limits.MaxLoginFailuresPerIp,
                limits.LoginLockout))
        {
            _logger.LogWarning("Logins from {Ip} refused for {Lockout}: {Limit} wrong logins",
                ctx.Connection.RemoteIpAddress, limits.LoginLockout, limits.MaxLoginFailuresPerIp);
        }

        if (await LoginFailures.CountAsync(_cacheManager.Shared, accountKey,
                limits.MaxLoginFailuresPerAccount, limits.LoginLockout))
        {
            _logger.LogWarning("Logins for {Username} refused for {Lockout}: {Limit} wrong passwords",
                ctx.Packet.Username, limits.LoginLockout, limits.MaxLoginFailuresPerAccount);
        }

        ctx.Connection.Send(new LoginFailed
        {
            Status = LoginFailedBecause.INVALID_CREDENTIALS.AsString(EnumFormat.EnumMemberValue)!
        });
        CountOnTheConnection(ctx, limits);
    }

    /// <summary>S2-09: a login from a locked IP or for a locked account, refused before the password is checked</summary>
    private static void Refuse(AuthPacketContext<LoginRequest> ctx, HostingOptions limits)
    {
        ctx.Connection.Send(new LoginFailed { Status = LoginFailedBecause.LOCKED.AsString(EnumFormat.EnumMemberValue)! });
        CountOnTheConnection(ctx, limits);
    }

    /// <summary>The client reconnects for each try: a connection that keeps failing is a bot, closed</summary>
    private static void CountOnTheConnection(AuthPacketContext<LoginRequest> ctx, HostingOptions limits)
    {
        if (limits.MaxLoginFailuresPerConnection > 0 &&
            ++ctx.Connection.LoginFailures >= limits.MaxLoginFailuresPerConnection)
        {
            ctx.Connection.Close();
        }
    }

    /// <summary>
    /// S2-87: the session of the account belongs to a core (the owner key, <c>account:core:{id}</c>, holds <c>{core id}/{session key}</c>, as
    /// <c>SessionManager.Owner</c> writes it) and that core is gone: its <c>core:alive:{core id}</c> has expired, which takes at least 15 s of no
    /// renewal, three missed. Then both keys are freed at once, in one step and only while they still are that session's, so the login does not
    /// wait for their TTL. A core with no address of its own writes no alive key: its sessions are never freed this way. No owner key (a login on its way to the game has an account key and no owner yet), an owner that is alive, or a cache
    /// that cannot be read: nothing is freed and the login waits as before. A core that only stalled and comes back finds another session holding the account
    /// and ends its own connection; whatever it still writes is refused by the session number (ADR-004).
    /// </summary>
    private async Task<bool> FreeIfTheOwnerIsGoneAsync(Guid accountId)
    {
        try
        {
            var shared = _cacheManager.Shared;
            var ownerKey = $"account:core:{accountId}";
            var owner = await shared.GetAsync<string>(ownerKey);
            if (owner is null) return false;
            var slash = owner.LastIndexOf('/');
            if (slash <= 0 || !uint.TryParse(owner.AsSpan(slash + 1), out var sessionKey)) return false;
            // a core with no address of its own (unspecified, or none advertised) writes no alive key at all, so its silence says nothing
            var host = owner[..slash];
            var colon = host.LastIndexOf(':');
            if (colon <= 0 || !IPAddress.TryParse(host[..colon].Trim('[', ']'), out var address) ||
                address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) return false;
            if (await shared.ExistsAsync($"core:alive:{owner[..slash]}") != 0) return false;
            if (await shared.DelIfEqualsAsync(ownerKey, owner, $"account:token:{accountId}", sessionKey) == 0) return false;
            _logger.LogWarning("The core that owned the session of {AccountId} is gone: its session keys are freed", accountId);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "The owner of the session of {AccountId} could not be checked: waiting as before", accountId);
            return false;
        }
    }

    private async Task<bool> CheckExistingConnectionOfAsync(AccountData account)
    {
        var isLoggedIn = await _cacheManager.Shared.ExistsAsync($"account:token:{account.Id}");

        return isLoggedIn == 1;
    }

    /// <summary>
    /// The right password of an account in the game: its session is closed (on whichever core it is: a message all of
    /// them hear, and each closes it the normal way, with the logout save) and this login waits up to
    /// <see cref="HostingOptions.LoginTakeOverWait"/> for the account key to go, which only happens after that save. True when it went:
    /// the login goes on and reads the character after the save. Otherwise ALREADY, and the next try finds it closed.
    /// </summary>
    private async Task<bool> TakeOverAsync(AuthPacketContext<LoginRequest> ctx, AccountData account,
        HostingOptions limits, CancellationToken token)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        if (Waiting.AddOrUpdate(ip, 1, static (_, n) => n + 1) > limits.MaxWaitingLoginsPerIp)
        {
            Leave(ip);
            return false;
        }

        try
        {
            if (await _cacheManager.Shared.SetIfAbsentAsync($"account:takeover:{account.Id}", 1, TakeOverEvery))
            {
                _logger.LogInformation("Account {AccountId} logged in again from {Ip}: closing its session in the game",
                    account.Id, ip);
                await _cacheManager.PublishAsync("account:drop-connection", account.Id);
            }

            var until = DateTime.UtcNow + limits.LoginTakeOverWait;
            while (await CheckExistingConnectionOfAsync(account))
            {
                if (DateTime.UtcNow >= until) return false;
                if (await FreeIfTheOwnerIsGoneAsync(account.Id)) continue;
                await Task.Delay(50, token);
            }

            return true;
        }
        finally
        {
            Leave(ip);
        }
    }

    private static void Leave(IPAddress ip)
    {
        // the last one takes the entry out, only if it is still 1: a login of that address that came in the same
        // moment made it 2, and then this one counts down instead
        while (Waiting.TryGetValue(ip, out var n))
        {
            if (n <= 1 ? Waiting.TryRemove(KeyValuePair.Create(ip, n)) : Waiting.TryUpdate(ip, n - 1, n)) return;
        }
    }
}