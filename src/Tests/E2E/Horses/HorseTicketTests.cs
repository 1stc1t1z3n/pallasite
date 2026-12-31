using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The Stable Boy (horse piece 4): the dialog, one ticket and its yang, the ride seen by another bot, the level, and the end of the hire</summary>
public sealed class HorseTicketServer : IAsyncLifetime
{
    public TestServer Server { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        // the Stable Boy is the test monster; a ticket lasts 6 seconds here (the real 10 minutes are in the unit tests)
        Server = new TestServer { GameSettings = o => (o.Horse.StableBoyVnum, o.Horse.TicketSeconds) = (TestServer.WildDog, 6) };
        await Server.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();
}

public sealed class HorseTicketTests(HorseTicketServer fixture) : IClassFixture<HorseTicketServer>
{
    private TestServer Server => fixture.Server;

    private async Task<(HeadlessClient Bot, PlayerEntity Player, uint Npc)> ArriveAsync(string name, byte level, uint gold, CancellationToken ct)
    {
        var (bot, _) = await Server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        var player = (PlayerEntity)Server.Player(name);
        await Server.OnTheTickAsync(() =>
        {
            player.Player.Level = level;
            player.SetPoint(EPoint.GOLD, gold);
        });
        var npc = Server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);
        return (bot, player, npc.Vid);
    }

    private static async Task AskAndHireAsync(HeadlessClient bot, uint npc, CancellationToken ct)
    {
        await bot.SendAsync(new ClickNpc { Vid = npc }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
    }

    [Fact]
    public async Task ATicket_IsPaidOnce_PutsHimOnTheHorseForAnotherToSee_AndEndsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (rider, player, npc) = await ArriveAsync("Ticketer", 10, 5_000, ct);
        await using var _r = rider;
        var (watcher, _) = await Server.EnterGameAsync("watcher1", "Watcher1", ct);
        await using var _w = watcher;
        var comes = watcher.WaitForAsync<CharacterUpdate>(p => p.Vid == player.Vid && p.MountVnum == 20101u, TimeSpan.FromSeconds(15), ct);

        var goes = watcher.WaitForAsync<CharacterUpdate>(p => p.Vid == player.Vid && p.MountVnum == 0u, TimeSpan.FromSeconds(20), ct);
        await AskAndHireAsync(rider, npc, ct);
        try { await comes; }
        catch (TimeoutException)
        {
            rider.PacketLog.Where(e => !e.Sent).Select(e => e.Packet).OfType<ChatOutcoming>().Select(m => m.Message).Should().BeEmpty("what the rider was told instead");
            throw;
        }

        player.Player.Gold.Should().Be(3_000u, "2,000 Yang, once");
        player.MountVnum.Should().Be(20101u);

        // a second click while the ticket runs charges nothing
        await AskAndHireAsync(rider, npc, ct);
        await rider.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Horse.TicketHeld.Format(Language.Pt, 1), HeadlessClient.DefaultTimeout, ct);
        player.Player.Gold.Should().Be(3_000u);

        await goes; // the six seconds are over
        player.MountVnum.Should().Be(0u);
    }

    [Fact]
    public async Task AtLevelNine_TheAnswerIsTheLevel_AndNothingIsTakenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("Nine", 9, 5_000, ct);
        await using var _ = bot;

        await AskAndHireAsync(bot, npc, ct);

        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Horse.TicketLevel.Format(Language.Pt, 10), HeadlessClient.DefaultTimeout, ct);
        player.Player.Gold.Should().Be(5_000u);
        player.MountVnum.Should().Be(0u);
    }

    /// <summary>Horse piece 7: a dead horse is not called, the Stable Boy revives it for the herb of its kind, once</summary>
    [Fact]
    public async Task ADeadHorse_IsRevivedByTheStableBoyForTheHerb_OnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("Reviver", 20, 0, ct);
        await using var _b = bot;
        await Server.OnTheTickAsync(() =>
        {
            player.GiveHorse(5);
            player.Player.HorseHealth = 0; // starved
            player.RollInclusive = (_, _) => 1;
        });
        var herb = await Server.GiveItemAsync(player, TestServer.HorseHerb);
        await Server.OnTheTickAsync(() => player.CallHorse(out _).Should().Be(Texts.Horse.Dead, "a dead horse is not called"));

        await bot.SendAsync(new ClickNpc { Vid = npc }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        var told = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Horse.Revived.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await told;

        player.Player.HorseHealth.Should().Be(HorseRules.MaxHealth(5));
        await Server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.HorseHerb, "the herb is used up"));
        _ = herb;
    }
}
