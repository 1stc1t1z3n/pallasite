using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Auth.Packets;
using Pallasite.Auth.Persistence;
using Pallasite.Core.Networking;
using Pallasite.Core.Packets;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace E2E;

/// <summary>
/// A login that finds the account's session owned by a core that is gone (its alive key expired) frees the session keys at once; one that finds
/// no owner, or a living one, waits as before. A core that stalled and comes back ends the connection whose account another session took.
/// </summary>
public sealed class OwnerGoneTests
{
    private static async Task<string?> LoginAsync(TestServer server, string username, CancellationToken ct)
    {
        await using var auth = await PacketConnection.ConnectAsync("auth", server.Auth,
            Client.GetPacketReader(HostingOptions.MODE_AUTH), (_, _, _) => { }, Client.DefaultTimeout, ct);
        await auth.WaitForAsync<GcPhase>(p => p.Phase == EPhase.AUTH, Client.DefaultTimeout, ct);
        await auth.SendAsync(new LoginRequest { Username = username, Password = TestServer.Password, EncryptKey = new uint[4] }, ct);
        var reply = await auth.WaitForAsync<object>(p => p is LoginSuccess or LoginFailed, Client.DefaultTimeout, ct);
        return (reply as LoginFailed)?.Status;
    }

    /// <summary>A session of the account that some core holds: the account key and the owner key, as the game writes them</summary>
    private static async Task<Guid> HoldAsync(TestServer server, string username, string core, uint key, bool owner, bool alive)
    {
        await server.CreateAccountAsync(username);
        using var scope = server.Services.CreateScope();
        var id = (await scope.ServiceProvider.GetRequiredService<IAccountManager>().FindByNameAsync(username))!.Id;
        var shared = server.Services.GetRequiredService<ICacheManager>().Shared;
        await shared.SetAsync($"account:token:{id}", key, TimeSpan.FromMinutes(5));
        if (owner) await shared.SetAsync($"account:core:{id}", $"{core}/{key}", TimeSpan.FromMinutes(5));
        if (alive) await shared.SetAsync($"core:alive:{core}", "x", TimeSpan.FromMinutes(5));
        return id;
    }

    [Fact]
    public async Task AnOwnerThatIsGone_IsFreedAtOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var id = await HoldAsync(server, "ghost", "10.9.9.9:13001", 99, owner: true, alive: false);

        (await LoginAsync(server, "ghost", ct)).Should().BeNull("the login went through without waiting for the keys to expire");
        server.Logs.Should().Contain(m => m.Contains("is gone: its session keys are freed", StringComparison.Ordinal));
        id.Should().NotBeEmpty();
    }

    [Fact]
    public async Task NoOwner_OrALivingOne_WaitsAsBeforeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Hosting = (mode, o) => { if (mode == HostingOptions.MODE_AUTH) o.LoginTakeOverWait = TimeSpan.FromSeconds(1); } };
        await server.InitializeAsync();
        await HoldAsync(server, "onway", "10.9.9.9:13001", 99, owner: false, alive: false); // a login on its way to the game
        await HoldAsync(server, "living", "10.9.9.8:13001", 98, owner: true, alive: true);

        var waited = System.Diagnostics.Stopwatch.StartNew();
        (await LoginAsync(server, "onway", ct)).Should().Be("ALREADY");
        waited.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(900), "the login waited the whole of LoginTakeOverWait before it was refused");
        (await LoginAsync(server, "living", ct)).Should().Be("ALREADY");
    }

    [Fact]
    public async Task ACoreThatWasAway_EndsTheConnectionWhoseAccountAnotherSessionTookAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("stalled", "Stalled", ct);
        await using var _a = bot;
        var connection = (GameConnection)server.Player("Stalled").Connection;
        var cache = server.Services.GetRequiredService<ICacheManager>().Shared;
        bot.AnswerPings = false; // only the renewal of the core's own key can end it here

        await cache.DelAsync(SessionManager.AliveKey(connection.Server)); // it was away longer than the TTL
        await cache.SetAsync($"account:token:{connection.AccountId}", connection.SessionKey + 1, TimeSpan.FromMinutes(5)); // a login took the account

        await connection.Closing.WaitAsync(TimeSpan.FromSeconds(15), ct);
        server.Logs.Should().Contain(m => m.Contains("taken while this core was away", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnOwnerWithNoAddressOfItsOwn_IsNeverFreedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Hosting = (mode, o) => { if (mode == HostingOptions.MODE_AUTH) o.LoginTakeOverWait = TimeSpan.FromSeconds(1); } };
        await server.InitializeAsync();
        await HoldAsync(server, "noaddr", "0.0.0.0:13001", 97, owner: true, alive: false);
        await HoldAsync(server, "nohost", ":13001", 96, owner: true, alive: false);

        (await LoginAsync(server, "noaddr", ct)).Should().Be("ALREADY", "a core with no address writes no alive key: its silence says nothing");
        (await LoginAsync(server, "nohost", ct)).Should().Be("ALREADY");
    }

    [Fact]
    public async Task AfterTheFreeing_TheWriteOfTheOldSessionIsRefused_OnceTheNewLoginSelectedItsCharacterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (first, character) = await server.EnterGameAsync("freed", "Freed", ct);
        await using var _a = first;
        var oldPlayer = (Pallasite.Game.World.Entities.PlayerEntity)server.Player("Freed");
        var oldSession = oldPlayer.Session!;
        var connection = (GameConnection)oldPlayer.Connection;
        var cache = server.Services.GetRequiredService<ICacheManager>().Shared;
        await cache.DelAsync(SessionManager.AliveKey(connection.Server)); // its core looks gone: the login frees the keys without waiting

        var (second, _) = await server.EnterGameAsync("freed", "Freed", ct);
        await using var _b = second;

        var queue = server.Services.GetRequiredService<Pallasite.Game.Persistence.WriteBehindQueue>();
        var late = oldPlayer.Player.Clone();
        late.Gold = 123456;
        var write = async () => await queue.SavePlayerCommittedAsync(late, oldSession);
        await write.Should().ThrowAsync<Exception>("the older session is behind the number the new login raised");
        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<IPlayerManager>().GetPlayerAsync(character.Id))!.Gold.Should().NotBe(123456u);
    }
}
