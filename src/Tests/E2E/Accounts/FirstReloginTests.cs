using AwesomeAssertions;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Auth.Packets;
using Pallasite.Core.Packets;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace E2E;

/// <summary>
/// A login with the right password while the account is in the game: the old session is closed the normal way (its
/// save), and the login waits for it and gets in at the first try. Each test has its own server: the waits of an
/// address are counted by the process.
/// </summary>
public sealed class FirstReloginTests
{
    private const uint Earned = 4_321;

    // The connection was lost without a word (the server still sees it open): the player logs in again at once
    [Fact]
    public async Task ASilentlyLostSession_TheNextLoginGetsInAtTheFirstTry_WithItsSaveAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (lost, _) = await server.EnterGameAsync("perdido", "Perdido", ct);
        await using var _ = lost;
        lost.AnswerPings = false; // the client is gone: nothing comes from it any more
        var initial = server.Player("Perdido").Player.Gold;
        await server.OnTheTickAsync(() => server.Player("Perdido").Player.Gold += Earned); // only in memory

        var (back, _) = await server.EnterGameAsync("perdido", "Perdido", ct);
        await using var __ = back;

        server.Player("Perdido").Player.Gold.Should().Be(initial + Earned, "the login read the character after the save");
        await back.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Session.PreviousClosed.Format(Language.Pt),
            Client.DefaultTimeout, ct);
        await lost.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Session.EnteredElsewhere.Format(Language.Pt),
            Client.DefaultTimeout, ct);
        server.Logs.Should().ContainSingle(m => m.Contains("closing its session in the game"));
    }

    // Two people with the same account taking turns: the second takes the session once; the first, back at once, is
    // refused and drops nobody, so the database is not loaded over and over
    [Fact]
    public async Task TwoPeopleTakingTurns_IsNotALoopOfLoadsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Hosting = (mode, o) => { if (mode == HostingOptions.MODE_AUTH) o.LoginTakeOverWait = TimeSpan.FromSeconds(1); } };
        await server.InitializeAsync();
        var (one, _) = await server.EnterGameAsync("partilha", "Partilha", ct);
        await using var _ = one;
        var (two, _) = await server.EnterGameAsync("partilha", "Partilha", ct);
        await using var __ = two;
        var session = (Pallasite.Core.Networking.Connection)server.Player("Partilha").Connection;

        await using var auth = await AuthAsync(server, ct);
        (await LoginAsync(auth, TestServer.Password, ct)).Should().Be("ALREADY");

        server.Player("Partilha").Connection.Should().BeSameAs(session, "the session that got in stays");
        session.IsClosed.Should().BeFalse();
        server.Logs.Count(m => m.Contains("closing its session in the game")).Should().Be(1);
    }

    // A wrong password never closes anybody, and counts as a failure as before
    [Fact]
    public async Task AWrongPassword_ClosesNobodyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (player, _) = await server.EnterGameAsync("errada", "Errada", ct);
        await using var _ = player;

        await using var auth = await AuthAsync(server, ct);
        (await LoginAsync(auth, "nao-e-esta", ct, "errada")).Should().Be("WRONGPWD");

        await player.ChatAsync("ainda aqui", ct); // the session goes on: it answers on the tick
        await player.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("ainda aqui", StringComparison.Ordinal),
            Client.DefaultTimeout, ct);
        server.Logs.Should().NotContain(m => m.Contains("closing its session in the game"));
    }

    private static async Task<PacketConnection> AuthAsync(TestServer server, CancellationToken ct)
    {
        var auth = await PacketConnection.ConnectAsync("auth", server.Auth,
            Client.GetPacketReader(HostingOptions.MODE_AUTH), (_, _, _) => { }, Client.DefaultTimeout, ct);
        await auth.WaitForAsync<GcPhase>(p => p.Phase == EPhase.AUTH, Client.DefaultTimeout, ct);
        return auth;
    }

    private static async Task<string?> LoginAsync(PacketConnection auth, string password, CancellationToken ct,
        string username = "partilha")
    {
        await auth.SendAsync(new LoginRequest { Username = username, Password = password, EncryptKey = new uint[4] }, ct);
        var reply = await auth.WaitForAsync<object>(p => p is LoginSuccess or LoginFailed, Client.DefaultTimeout, ct);
        return (reply as LoginFailed)?.Status;
    }
}
