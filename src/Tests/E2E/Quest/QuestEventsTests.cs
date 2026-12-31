using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>QM-04: a quest hears the events of its player, played by bots: the kill of a 101 also for a member next to it, never for one far away</summary>
public sealed class QuestEventsTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    /// <summary>Writes down every event of its player</summary>
    public sealed class Probe(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        private readonly List<QuestEventArgs> _seen = [];

        /// <summary>For each use: the used item was already out of the bag when the quest heard it</summary>
        private readonly List<bool> _gone = [];

        public bool[] UsedItemWasGone() { lock (_seen) return [.. _gone]; }

        public override void Init()
        {
            foreach (var kind in Enum.GetValues<QuestEventKind>())
            {
                RegisterEvent(kind, e =>
                {
                    if (kind == QuestEventKind.Use) lock (_seen) _gone.Add(!((PlayerEntity)Player).Inventory.Items.Any(i => i.ItemId == e.Id));
                    lock (_seen) _seen.Add(e);
                    return Task.CompletedTask;
                });
            }
        }

        public QuestEventKind[] Kinds()
        {
            lock (_seen) return [.. _seen.Select(e => e.Kind)];
        }

        public QuestEventArgs[] Of(QuestEventKind kind)
        {
            lock (_seen) return [.. _seen.Where(e => e.Kind == kind)];
        }
    }

    private static async Task<TestServer> ServerAsync()
    {
        var server = new TestServer { Copies = [171] };
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(Probe));
        return server;
    }

    private static Task WaitAsync(TestServer server, Func<bool> condition, CancellationToken ct) =>
        server.WaitOnTheTickAsync(condition, "the quest event", ct); // the probe's lists are written on the tick

    private static Probe ProbeOf(PlayerEntity player) => player.GetQuestInstance<Probe>()!;

    [Fact]
    public async Task AKill_ReachesTheKiller_AndTheMemberNextToIt_NotTheOneFarAway()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (killer, _) = await server.EnterGameAsync("evtkiller", "EvtKiller", ct);
        var (friend, _) = await server.EnterGameAsync("evtfriend", "EvtFriend", ct);
        await using var _ = killer;
        await using var __ = friend;
        var lead = (PlayerEntity)server.Player("EvtKiller");
        var guest = (PlayerEntity)server.Player("EvtFriend");
        await killer.SendAsync(new PartyInviteRequest { Vid = guest.Vid }, ct);
        await friend.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await friend.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await killer.WaitForAsync<PartyLink>(p => p.Pid == guest.Player.Id, Timeout, ct);
        ProbeOf(lead).Of(QuestEventKind.PartyJoin).Should().HaveCount(1, "the leader made the party");
        ProbeOf(guest).Of(QuestEventKind.PartyJoin).Should().HaveCount(1);

        var dog = server.SpawnMonster(TestServer.WildDog, lead.PositionX + 100, lead.PositionY);
        await killer.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        await TestServer.KillAsync(killer, lead, dog, ct, 0);
        await WaitAsync(server, () => ProbeOf(guest).Of(QuestEventKind.Kill).Length == 1, ct);
        ProbeOf(lead).Of(QuestEventKind.Kill).Should().Equal(new QuestEventArgs(QuestEventKind.Kill, TestServer.WildDog, Victim: dog));
        ProbeOf(guest).Of(QuestEventKind.Kill).Should().Equal(new QuestEventArgs(QuestEventKind.Kill, TestServer.WildDog, Victim: dog, Own: false)); // a member's kill is told, but is not his own hand

        await server.OnTheTickAsync(() => guest.PositionX += 10_000); // outside the 5,000 units of the next kill
        var second = server.SpawnMonster(TestServer.WildDog, lead.PositionX + 100, lead.PositionY);
        await killer.WaitForAsync<SpawnCharacter>(s => s.Vid == second.Vid, Timeout, ct);
        await TestServer.KillAsync(killer, lead, second, ct, 0);
        await WaitAsync(server, () => ProbeOf(lead).Of(QuestEventKind.Kill).Length == 2, ct);
        ProbeOf(guest).Of(QuestEventKind.Kill).Should().HaveCount(1, "he was far away");
    }

    [Fact]
    public async Task LoginUseEquipLevelUpAndLogout_ReachTheQuestOnceEach()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("evtlone", "EvtLone", ct);
        var player = (PlayerEntity)server.Player("EvtLone");
        var probe = ProbeOf(player);
        await WaitAsync(server, () => probe.Of(QuestEventKind.Login).Length == 1, ct);

        await server.GiveItemAsync(player, TestServer.SpeedPotion);
        var potion = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.SpeedPotion, Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = potion.Window, Position = potion.Position }, ct);
        await WaitAsync(server, () => probe.Of(QuestEventKind.Use).Length == 1, ct);
        probe.Of(QuestEventKind.Use).Single().Should().Be(new QuestEventArgs(QuestEventKind.Use, TestServer.SpeedPotion, 1));
        probe.UsedItemWasGone().Should().Equal(true); // heard after the item left the bag

        await server.GiveItemAsync(player, TestServer.Sword);
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = sword.Window, Position = sword.Position }, ct);
        await WaitAsync(server, () => probe.Of(QuestEventKind.Equip).Length == 1, ct);
        probe.Of(QuestEventKind.Equip).Single().Id.Should().Be(TestServer.Sword);

        var level = player.GetPoint(EPoint.LEVEL);
        await server.OnTheTickAsync(() => player.AddPoint(EPoint.EXPERIENCE, (int)player.GetPoint(EPoint.NEEDED_EXPERIENCE)));
        await WaitAsync(server, () => probe.Of(QuestEventKind.LevelUp).Length >= 1, ct);
        probe.Of(QuestEventKind.LevelUp)[0].Id.Should().Be((uint)level + 1);

        probe.Of(QuestEventKind.Logout).Should().BeEmpty();
        await bot.DisposeAsync();
        await WaitAsync(server, () => probe.Of(QuestEventKind.Logout).Length == 1, ct);
        probe.Of(QuestEventKind.Login).Should().HaveCount(1);
    }
}
