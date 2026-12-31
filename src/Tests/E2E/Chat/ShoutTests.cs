using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using Pallasite.Game.Persistence.Entities;

namespace E2E;

/// <summary>A shout is its kingdom's, on every process; what another process sends is checked and limited</summary>
public sealed class ShoutTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static Task ShoutAsync(HeadlessClient bot, string text, CancellationToken ct) =>
        bot.SendAsync(new ChatIncoming { MessageType = ChatMessageType.SHOUT, Message = text }, ct);

    private static Task<ChatOutcoming> ReadsAsync(HeadlessClient bot, string line, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.SHOUT && m.Message == line, Timeout, ct);

    private static int Shouts(HeadlessClient bot) =>
        bot.PacketLog.Count(e => e.Packet is ChatOutcoming m && m.MessageType == ChatMessageType.SHOUT);

    private static Task KingdomAsync(TestServer server, string name, EEmpire kingdom) =>
        server.OnTheTickAsync(() => ((PlayerEntity)server.Player(name)).Empire = kingdom);

    [Fact]
    public async Task AShout_ReachesItsKingdomAndTheStaff_OnBothProcesses_AsTheReadersKingdomAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var one = new TestServer();
        await using var two = new TestServer();
        await one.InitializeAsync();
        await two.InitializeAsync();
        await using var shouter = (await one.EnterGameAsync("grito1", "Grito1", ct)).Item1;
        await using var same = (await one.EnterGameAsync("grito2", "Grito2", ct)).Item1;
        await using var other = (await one.EnterGameAsync("grito3", "Grito3", ct)).Item1;
        await using var staff = (await one.EnterGameAsync("grito4", "Grito4", ct)).Item1;
        await using var farSame = (await two.EnterGameAsync("grito5", "Grito5", ct)).Item1;
        await using var farOther = (await two.EnterGameAsync("grito6", "Grito6", ct)).Item1;
        foreach (var (server, name, kingdom) in new[]
                 {
                     (one, "Grito1", EEmpire.CHUNJO), (one, "Grito2", EEmpire.CHUNJO), (one, "Grito3", EEmpire.JINNO),
                     (one, "Grito4", EEmpire.JINNO), (two, "Grito5", EEmpire.CHUNJO), (two, "Grito6", EEmpire.SHINSOO)
                 })
        {
            await KingdomAsync(server, name, kingdom);
        }

        await one.OnTheTickAsync(() =>
        {
            ((PlayerEntity)one.Player("Grito1")).Player.Level = 15;
            one.Player("Grito4").Groups.Add(PermGroup.OperatorGroup);
        });

        // the shared cache of the two
        var relay = one.Services.GetRequiredService<ICacheManager>().Shared.Subscribe();
        relay.Register<ShoutChatMessage>(ShoutChatMessage.Channel, m =>
            _ = two.Services.GetRequiredService<ICacheManager>().Shared.PublishAsync(ShoutChatMessage.Channel, m).AsTask());
        relay.Listen();

        await ShoutAsync(shouter, "a mim", ct);
        foreach (var (reader, server, name) in new[]
                 {
                     (shouter, one, "Grito1"), (same, one, "Grito2"), (staff, one, "Grito4"), (farSame, two, "Grito5")
                 })
        {
            var line = await ReadsAsync(reader, "Grito1 : a mim", ct);
            (line.Vid, line.Empire).Should().Be((0u, server.Player(name).Empire), "no vid, and the reader's kingdom");
        }

        // a staff member who watches reads it too, and stays unseen
        await one.OnTheTickAsync(() => ((PlayerEntity)one.Player("Grito4")).ToggleWatching().Should().NotBeNull());
        await one.Services.GetRequiredService<ICacheManager>().Shared.PublishAsync(ShoutChatMessage.Channel,
            new ShoutChatMessage { OwnerCore = Guid.NewGuid(), Kingdom = EEmpire.CHUNJO, Message = "Longe : vigia" });
        (await ReadsAsync(staff, "Longe : vigia", ct)).Empire.Should().Be(EEmpire.JINNO);
        await one.OnTheTickAsync(() => ((PlayerEntity)one.Player("Grito4")).Invisible.Should().BeTrue());
        await ReadsAsync(shouter, "Longe : vigia", ct);
        await ReadsAsync(farSame, "Longe : vigia", ct);

        // the next one is too early: dropped, with the wait
        await ShoutAsync(shouter, "outra", ct);
        await shouter.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Chat.ShoutTooSoon.Format(Language.Pt, 15) ||
                                                      m.Message == Texts.Chat.ShoutTooSoon.Format(Language.Pt, 14), Timeout, ct);

        await other.SyncAsync(ct);
        await farOther.SyncAsync(ct);
        await farSame.SyncAsync(ct);
        Shouts(other).Should().Be(0, "another kingdom gets nothing");
        Shouts(farOther).Should().Be(0);
        Shouts(shouter).Should().Be(2);
        Shouts(farSame).Should().Be(2);
    }

    [Fact]
    public async Task LinesOfAnotherProcess_AreCheckedCleanedAndLimitedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Chat.RemoteLinesPerSecond = 5 };
        await server.InitializeAsync();
        await using var reader = (await server.EnterGameAsync("grito7", "Grito7", ct)).Item1;
        var kingdom = server.Player("Grito7").Empire;
        var cache = server.Services.GetRequiredService<ICacheManager>().Shared;
        ShoutChatMessage From(string text, EEmpire? of = null) => new() { OwnerCore = Guid.NewGuid(), Kingdom = of ?? kingdom, Message = text };

        await cache.PublishAsync(ShoutChatMessage.Channel, From(new string('a', ChatManager.MaxLineLength + 1)));
        await cache.PublishAsync(ShoutChatMessage.Channel, From("Longe : nada", EEmpire.NEUTRAL));
        await cache.PublishAsync(ShoutChatMessage.Channel, From("Longe : fim\n\u0001"));
        await ReadsAsync(reader, "Longe : fim ", ct);

        for (var i = 0; i < 20; i++) await cache.PublishAsync(ShoutChatMessage.Channel, From($"Longe : {i}"));
        await reader.SyncAsync(ct);

        // five a second; the publishing may cross into one more second
        Shouts(reader).Should().BeInRange(5, 10);
        server.Logs.Should().ContainSingle(l => l.Contains("chat lines of other processes", StringComparison.Ordinal));
    }
}
