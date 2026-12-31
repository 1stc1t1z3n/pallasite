using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.Content;
using Pallasite.Game.Quest;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.Quest.Scripts;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>QM-04: the events of a player that its quests listen to, with a condition: what fires and what does not</summary>
public class QuestEventsTests
{
    private const uint Skipped = 999; // the probe's kill condition: every monster but this one

    /// <summary>Listens to every event and writes down what it saw; the kill has a condition</summary>
    internal sealed class Probe(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public List<QuestEventArgs> Seen { get; } = [];

        public override void Init()
        {
            foreach (var kind in Enum.GetValues<QuestEventKind>())
            {
                RegisterEvent(kind, e =>
                {
                    Seen.Add(e);
                    return Task.CompletedTask;
                }, kind == QuestEventKind.Kill ? e => e.Id != Skipped : null);
            }
        }
    }

    /// <summary>Its kill callback throws, and another quest of the same player still has to hear the kill</summary>
    internal sealed class Broken(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() => RegisterEvent(QuestEventKind.Kill, _ => throw new InvalidOperationException("a quest with a fault"));
    }

    /// <summary>Its Logout callback waits: a fault of the quest, which the server says</summary>
    internal sealed class Slow(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() => RegisterEvent(QuestEventKind.Logout, async _ => await Task.Delay(50));
    }

    private static MonsterEntity Mob(TickWorld world) => (MonsterEntity)world.AnyMonster;

    private static QuestManager Quests(params Type[] types)
    {
        var quests = new QuestManager(new ServiceCollection().BuildServiceProvider(), NullLogger<QuestManager>.Instance);
        foreach (var type in types) quests.RegisterQuest(type);
        return quests;
    }

    private static TickWorld Party(QuestManager? quests, int members = 3)
    {
        var world = new TickWorld(mobs: 1, players: members);
        var mob = Mob(world);
        for (var i = 0; i < members; i++) world.Players[i].Player.Id = (uint)(i + 1);
        var party = new PartyData
        {
            LeaderId = 1,
            Members = [.. world.Players.Select(p => new PartyMember(p.Player.Id, p.Name))],
        };
        foreach (var player in world.Players)
        {
            player.SetParty(party);
            player.Map = mob.Map;
            player.PositionX = mob.PositionX;
            player.PositionY = mob.PositionY;
            quests?.InitializePlayer(player);
        }

        return world;
    }

    private static List<QuestEventArgs> Seen(PlayerEntity player) => player.GetQuestInstance<Probe>()!.Seen;

    [Fact]
    public void AnEvent_FiresOnlyForTheQuestsThatListenToIt()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var player = world.Players[0];
        Quests(typeof(Probe)).InitializePlayer(player);
        player.QuestListens.Should().Be((1 << Enum.GetValues<QuestEventKind>().Length) - 1);

        player.RaiseQuestEvent(new(QuestEventKind.LevelUp, 5));
        player.RaiseQuestEvent(new(QuestEventKind.ShopBuy, 27001, 3));

        Seen(player).Should().Equal(new QuestEventArgs(QuestEventKind.LevelUp, 5), new QuestEventArgs(QuestEventKind.ShopBuy, 27001, 3));
    }

    [Fact]
    public void AQuestThatListensToNothing_IsNeverAskedAnything()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var player = world.Players[0];
        Quests(typeof(Broken)).InitializePlayer(player);
        player.QuestListens.Should().Be(1 << (int)QuestEventKind.Kill);

        player.RaiseQuestEvent(new(QuestEventKind.LevelUp, 5)); // nobody listens to it: nothing runs, nothing throws
    }

    [Fact]
    public void TheCondition_DecidesWhichKillsCount()
    {
        using var world = Party(Quests(typeof(Probe)), members: 1);
        var player = world.Players[0];

        player.RaiseQuestEvent(new(QuestEventKind.Kill, 101));
        player.RaiseQuestEvent(new(QuestEventKind.Kill, Skipped));

        Seen(player).Should().Equal(new QuestEventArgs(QuestEventKind.Kill, 101));
    }

    [Fact]
    public void AQuestThatThrows_DoesNotStopTheOthers_NorTheKill()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var player = world.Players[0];
        Quests(typeof(Broken), typeof(Probe)).InitializePlayer(player);

        var kill = () => player.RaiseKillToQuests(Mob(world));

        kill.Should().NotThrow();
        Seen(player).Should().ContainSingle().Which.Id.Should().Be(Mob(world).EntityClass);
    }

    [Fact]
    public void ALogoutCallbackThatWaits_IsAnErrorInTheLog_ButOneThatDoesNotIsNot()
    {
        using var world = new TickWorld(mobs: 0, players: 2);
        Quests(typeof(Probe)).InitializePlayer(world.Players[0]);
        Quests(typeof(Slow)).InitializePlayer(world.Players[1]);

        world.Players[0].RaiseQuestEvent(new(QuestEventKind.Logout));
        world.LoggedErrors.Should().Be(0);
        world.Players[1].RaiseQuestEvent(new(QuestEventKind.Logout));

        world.LoggedErrors.Should().Be(1);
        world.FirstErrors.Single().Should().Contain("Slow").And.Contain("Logout");
    }

    [Fact]
    public void AKillSaysWhetherTheMonsterWasCalledOrGivesNoLoot()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var player = world.Players[0];
        Quests(typeof(Probe)).InitializePlayer(player);
        var mob = Mob(world);

        player.RaiseKillToQuests(mob);
        mob.Called = true;
        player.RaiseKillToQuests(mob);
        mob.Called = false;
        mob.NoLoot = true;
        player.RaiseKillToQuests(mob);

        Seen(player).Select(e => e.Called).Should().Equal(false, true, true);
    }

    [Fact]
    public void AKill_ReachesTheKillerAndTheMembersNear_NotTheOneFarAway()
    {
        using var world = Party(Quests(typeof(Probe)));
        var mob = Mob(world);
        world.Players[2].PositionX = mob.PositionX + 10_000; // outside the 5,000 units

        world.Players[0].RaiseKillToQuests(mob);

        Seen(world.Players[0]).Should().ContainSingle();
        Seen(world.Players[1]).Should().ContainSingle("a member next to the monster counts, though he did not hit it");
        Seen(world.Players[2]).Should().BeEmpty();
    }

    [Fact]
    public void AKill_DoesNotReachAMemberOnAnotherMap()
    {
        using var world = Party(Quests(typeof(Probe)), members: 2);
        world.Players[1].Map = null;

        world.Players[0].RaiseKillToQuests(Mob(world));

        Seen(world.Players[0]).Should().ContainSingle();
        Seen(world.Players[1]).Should().BeEmpty();
    }

    [Fact]
    public void ADuelThatEnds_ReachesBothFighters_WithWhoWon()
    {
        using var world = new TickWorld(mobs: 0, players: 2);
        var (winner, loser) = (world.Players[0], world.Players[1]);
        winner.Player.Id = 1;
        loser.Player.Id = 2;
        var quests = Quests(typeof(Probe));
        quests.InitializePlayer(winner);
        quests.InitializePlayer(loser);
        var pvp = new PvpManager(world.World, new Pallasite.Core.Event.EventSystem(), TimeProvider.System);
        pvp.Request(winner, loser);
        pvp.Request(loser, winner);

        pvp.Died(loser, winner).Should().BeTrue();

        Seen(winner).Should().Equal(new QuestEventArgs(QuestEventKind.DuelEnd, Other: loser, Won: true));
        Seen(loser).Should().Equal(new QuestEventArgs(QuestEventKind.DuelEnd, Other: winner));
    }

    /// <summary>Who runs away from a duel gives nothing to the other, and gets nothing: only a duel that somebody won counts for a quest</summary>
    [Fact]
    public void ADuelThatEndsBecauseOneLeaves_ReachesNobody()
    {
        using var world = new TickWorld(mobs: 0, players: 2);
        var (stays, leaves) = (world.Players[0], world.Players[1]);
        stays.Player.Id = 1;
        leaves.Player.Id = 2;
        var quests = Quests(typeof(Probe));
        quests.InitializePlayer(stays);
        quests.InitializePlayer(leaves);
        var pvp = new PvpManager(world.World, new Pallasite.Core.Event.EventSystem(), TimeProvider.System);
        pvp.Request(stays, leaves);
        pvp.Request(leaves, stays);
        pvp.InDuel(stays, leaves).Should().BeTrue();

        pvp.Leave(leaves);

        pvp.InDuel(stays, leaves).Should().BeFalse();
        Seen(stays).Should().BeEmpty();
        Seen(leaves).Should().BeEmpty();
        pvp.Died(leaves, stays).Should().BeFalse("a death after it is no longer the duel's");
        Seen(stays).Should().BeEmpty();
    }

    /// <summary>Two of a party hit the same monster, and one hits it again when it is dead: each of them hears one kill</summary>
    [Fact]
    public void AMonsterThatDies_IsOneKill_ForEachOfTheParty()
    {
        using var world = Party(Quests(typeof(Probe)), members: 2);
        var mob = Mob(world);
        mob.Damage(world.Players[0], Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, 1);
        mob.Damage(world.Players[1], Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, 1);

        mob.Damage(world.Players[0], Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, int.MaxValue);
        mob.Damage(world.Players[1], Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, int.MaxValue);
        world.Tick(100);

        mob.Dead.Should().BeTrue();
        foreach (var player in world.Players) Seen(player).Count(e => e.Kind == QuestEventKind.Kill).Should().Be(1);
    }

    private const string Hunts = """
        // Two hunts of the same monster.
        quest both "Caçada" | "Hunt"

        npc captain = 20355
        monster prey = 101

        start {
            from captain
            offer {
                captain: "Vais?" | "Will you go?"
            }
        }

        step hunt {
            goal own: kill 200 prey alone "Teus" | "Your own"
            goal any: kill 200 prey "Todos" | "All"
            back to captain "Volta" | "Go back"

            on talk captain {
                if done {
                    finish {
                        yang 1
                    }
                }
            }
        }
        """;

    /// <summary>
    /// <c>alone</c> is for the one player who did most of the damage; the other goal stays with who struck last and his party, and hears nothing more.
    /// Each case: the parties, the damage of each before the last blow (of the player 0), what is changed before it, and the player of the <c>alone</c> goal
    /// </summary>
    [Theory]
    [InlineData("", new[] { 0, 0, 0 }, "", 0, "0", false)]
    [InlineData("", new[] { 0, 60, 30 }, "", 1, "0", false)]
    [InlineData("01", new[] { 0, 60, 30 }, "", 1, "01", false)]
    [InlineData("01", new[] { 0, 30, 60 }, "", 2, "01", false)] // a party's damage is not added up
    [InlineData("12", new[] { 20, 30, 40 }, "", 2, "0", false)] // told by himself: his mate hears nothing
    [InlineData("", new[] { 10, 40, 40 }, "", 1, "0", false)] // as much: who hit first
    [InlineData("", new[] { 10, 50, 30 }, "dead", 2, "0", false)]
    [InlineData("", new[] { 10, 50, 30 }, "far", 2, "0", false)]
    [InlineData("", new[] { 10, 50, 30 }, "gone", 2, "0", false)]
    [InlineData("", new[] { 0, 90, 0 }, "gone", 0, "0", false)]
    [InlineData("", new[] { 100, 500, 300 }, "", 1, "012", true)] // a stone: the others as before, each with his 5%
    [InlineData("02", new[] { 100, 500, 300 }, "", 1, "012", true)]
    public void AKillWithAlone_CountsForWhoDidMostOfTheDamage(string party, int[] damage, string before, int own, string any, bool stone)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(damage);
        using var world = new TickWorld(mobs: 1, players: 3, firstPlayerId: 1);
        var mob = Mob(world);
        if (stone) mob.Proto.Type = EEntityType.STONE;
        foreach (var player in world.Players) (player.Map, player.PositionX, player.PositionY) = (mob.Map, mob.PositionX, mob.PositionY);

        if (party.Length > 0)
        {
            var together = new PartyData { LeaderId = (uint)(party[0] - '0' + 1), Members = [.. party.Select(c => world.Players[c - '0']).Select(p => new PartyMember(p.Player.Id, p.Name))] };
            foreach (var c in party) world.Players[c - '0'].SetParty(together);
        }

        var script = QuestDefinition.Read("both.quest", Encoding.UTF8.GetBytes(Hunts.Replace("prey = 101", $"prey = {mob.EntityClass}", StringComparison.Ordinal)), new ContentReport())!.Script!;
        var quests = world.Players.Select(p =>
        {
            var quest = new ScriptQuest(new QuestState("both"), p, script);
            quest.Init();
            quest.State.SetName("hunt");
            p.Quests["both"] = quest;
            p.QuestListens |= 1 << (int)QuestEventKind.Kill;
            return quest;
        }).ToArray();

        mob.Health = 1000;
        for (var i = 0; i < 3; i++) if (damage[i] > 0) mob.OnDamageDealt(world.Players[i], damage[i], lethal: false);
        if (before == "dead") world.Players[1].Die();
        if (before == "far") world.Players[1].PositionX += 10_000;
        if (before == "gone") world.Players[1].Player.Id = 99; // nobody online has the number that hit
        mob.Health = 1;
        mob.Damage(world.Players[0], Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, 1);

        mob.Dead.Should().BeTrue();
        string Of(string flag) => string.Concat(Enumerable.Range(0, 3).Where(i => quests[i].State.GetFlag(flag) == 1));
        (Of("own"), Of("any")).Should().Be(($"{own}", any));
        quests.Max(q => Math.Max(q.State.GetFlag("own"), q.State.GetFlag("any"))).Should().Be(1, "each hears it once");
    }

    /// <summary>A quest that is no script knows nothing of <c>alone</c>: it is not told of a kill that is neither his nor his party's</summary>
    [Fact]
    public void AQuestOfThePlugins_IsNotToldOfAKillThatAnotherFinished()
    {
        using var world = Party(Quests(typeof(Probe)), members: 1);
        world.Players[0].RaiseOwnKillToQuests(Mob(world));
        Seen(world.Players[0]).Should().BeEmpty();
    }

    [Fact]
    public void WhenNobodyListens_AKillAllocatesNothing_AloneOrInAParty()
    {
        using var alone = new TickWorld(mobs: 1, players: 1);
        using var party = Party(null);
        for (var i = 0; i < 100; i++) // warm up
        {
            alone.Players[0].RaiseKillToQuests(Mob(alone));
            party.Players[0].RaiseKillToQuests(Mob(party));
        }

        AllocationProbe.Bytes(() =>
        {
            for (var i = 0; i < 1_000; i++)
            {
                alone.Players[0].RaiseKillToQuests(Mob(alone));
                party.Players[0].RaiseKillToQuests(Mob(party), party.Players[1]);
                alone.Players[0].RaiseOwnKillToQuests(Mob(alone));
            }
        }).Should().Be(0);
    }
}
