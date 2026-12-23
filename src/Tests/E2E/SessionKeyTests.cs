using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.Caching;
using Pallasite.Core.Networking;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The session lasts as long as its connection: pings that come late lose nothing, a key that is gone is put back, and another session's is never touched</summary>
public sealed class SessionKeyTests
{
    private const string Other = "metin2_map_other";
    private const int OtherX = 50_000, OtherY = 60_000;

    private static TestServer NewServer() => new() { MoreMaps = [$"{Other} 0 0 4 4"] };

    private static string KeyOf(Guid account) => $"account:token:{account}";

    [Fact]
    public async Task APauseLongerThanAPong_LosesNothing_AndTheNextWarpGoesThroughAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("keypause", "KeyPause", ct);
        await using var _a = bot;
        await Task.Delay(TimeSpan.FromSeconds(6), ct); // a pong has come: until now it kept the key for 6 seconds

        bot.AnswerPings = false; // a client that does not answer: frozen while it loads
        await Task.Delay(TimeSpan.FromSeconds(7), ct);
        bot.AnswerPings = true;
        await Task.Run(() => server.Player("KeyPause").Teleport(OtherX, OtherY), ct);
        await server.FollowWarpAsync("keypause", bot, "KeyPause", ct);

        server.Player("KeyPause").Map!.Name.Should().Be(Other);
        server.Logs.Should().NotContain(x => x.Contains("not the current session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AKeyThatIsGone_IsPutBackByThePong_AndTheNextWarpGoesThroughAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("keygone", "KeyGone", ct);
        await using var _a = bot;
        var connection = server.Player("KeyGone").Connection;
        var key = KeyOf(connection.AccountId!.Value);
        var cache = server.Services.GetRequiredService<ICacheManager>().Shared;

        await cache.DelAsync(key); // lost, as an expiry did
        await TestServer.WaitUntilAsync(async () => await cache.GetAsync<uint>(key) == connection.SessionKey, "the pong put the key back", ct);
        await Task.Run(() => server.Player("KeyGone").Teleport(OtherX, OtherY), ct);
        await server.FollowWarpAsync("keygone", bot, "KeyGone", ct);

        server.Player("KeyGone").Map!.Name.Should().Be(Other);
    }

    [Fact]
    public async Task AKeyTakenByAnotherSession_ClosesTheOlderConnection_AndStaysTheOthersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("keytaken", "KeyTaken", ct);
        await using var _a = bot;
        var connection = server.Player("KeyTaken").Connection;
        var closing = ((Connection)connection).Closing;
        var key = KeyOf(connection.AccountId!.Value);
        var cache = server.Services.GetRequiredService<ICacheManager>().Shared;
        var other = connection.SessionKey + 1;

        await cache.SetAsync(key, other, ExpiresIn.OneDay); // another login took the account

        await closing.WaitAsync(TimeSpan.FromSeconds(15), ct);
        (await cache.GetAsync<uint>(key)).Should().Be(other, "the end of the older connection takes nothing of the newer session's");
    }

    [Fact]
    public async Task ALoginWhileTheKeyIsGone_ClosesTheFirstConnection_BeforeTheCharactersAreReadAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("keytwo", "KeyTwo", ct);
        await using var _a = first;
        var connection = server.Player("KeyTwo").Connection;
        var closing = ((Connection)connection).Closing;
        var cache = server.Services.GetRequiredService<ICacheManager>().Shared;
        await cache.DelAsync(KeyOf(connection.AccountId!.Value)); // lost: auth no longer answers ALREADY

        await using var second = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "keytwo", TestServer.Password, cancellationToken: ct);
        await second.CreateOrSelectCharacterAsync("KeyTwo", Pallasite.API.Game.Types.Players.EPlayerClassGendered.SURA_MALE, ct);

        await closing.WaitAsync(TestServer.ConditionTimeout, ct); // the first one ended, and saved, before the second read the character
        second.Characters.Should().NotBeNull();
    }

    [Fact]
    public async Task AConnectionWhoseWarpIsPending_DoesNotPutTheKeyBack_WhenItAnswersAPingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("keywarp", "KeyWarp", ct);
        await using var _a = bot;
        var connection = server.Player("KeyWarp").Connection;
        var key = KeyOf(connection.AccountId!.Value);
        var cache = server.Services.GetRequiredService<ICacheManager>().Shared;
        await Task.Run(() => server.Player("KeyWarp").Teleport(OtherX, OtherY), ct);
        await bot.WaitForAsync<Warp>(null, HeadlessClient.DefaultTimeout, ct);
        await cache.DelAsync(key); // the next core's session was not made yet, and the old connection is still open and answers its pings

        await Task.Delay(TimeSpan.FromSeconds(7), ct);

        (await cache.ExistsAsync(key)).Should().Be(0, "a connection that handed its session over puts nothing back");
    }

    [Fact]
    public async Task APongTimeoutOfZero_StopsTheStart_ForTheGameAsync()
    {
#pragma warning disable CA2000 // disposed in the finally below, where the host that stopped may say its error again
        var server = new TestServer { Hosting = (mode, o) => { if (mode == "game") o.PongTimeout = TimeSpan.Zero; } };
#pragma warning restore CA2000
        try
        {
            var start = async () => await server.InitializeAsync();
            (await start.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain("PongTimeout");
        }
        finally
        {
            try
            {
                await server.DisposeAsync();
            }
            catch (Exception e) when (e.ToString().Contains("PongTimeout", StringComparison.Ordinal))
            {
                // the host that stopped says it again
            }
        }
    }

    [Fact]
    public async Task AConnectionThatIsClosing_PutsNothingBack_WhenAPongComesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("keyclose", "KeyClose", ct);
        await using var _a = bot;
        var connection = (Pallasite.Game.GameConnection)server.Player("KeyClose").Connection;
        var cacheManager = server.Services.GetRequiredService<ICacheManager>();
        var key = KeyOf(connection.AccountId!.Value);
        var closing = connection.Closing;
        connection.Close();
        await closing.WaitAsync(TestServer.ConditionTimeout, ct);
        await cacheManager.Shared.DelAsync(key);

        var result = await Pallasite.Game.SessionKeys.RenewSessionAsync(cacheManager, connection, TimeSpan.FromMinutes(2)); // a pong that was in flight

        result.Should().Be(3, "nothing to renew");
        (await cacheManager.Shared.ExistsAsync(key)).Should().Be(0);
    }
}
