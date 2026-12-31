using System.Runtime.CompilerServices;
using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.Game;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Shops;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The one question "why not now" (AR-01) against the lists it replaces. The old lists are written out here as they are in the code;
/// the table says where the new one refuses what an old one allowed. Nothing the old ones refused is ever allowed.
/// </summary>
public class WhyNotTests
{
    [Flags]
    private enum State
    {
        None = 0, MarketBusy = 1, Trade = 2, NpcShop = 4, OwnShop = 8, Visiting = 16, Dialog = 32, Pending = 64, Reward = 128, YangBusy = 256,
    }

    private static readonly State[] All = Enum.GetValues<State>().Where(s => s != State.None).ToArray();

    private static void Apply(PlayerEntity p, State s)
    {
        p.MarketBusy = s.HasFlag(State.MarketBusy);
        p.Trade = s.HasFlag(State.Trade) ? (Trade)RuntimeHelpers.GetUninitializedObject(typeof(Trade)) : null;
        p.Shop = s.HasFlag(State.NpcShop) ? Substitute.For<IShop>() : null;
        p.OwnShop = s.HasFlag(State.OwnShop) ? (PrivateShop)RuntimeHelpers.GetUninitializedObject(typeof(PrivateShop)) : null;
        p.Visiting = s.HasFlag(State.Visiting) ? (PrivateShop)RuntimeHelpers.GetUninitializedObject(typeof(PrivateShop)) : null;
        p.CurrentQuest = s.HasFlag(State.Dialog) ? Substitute.For<IQuest>() : null;
        p.PendingTrades = s.HasFlag(State.Pending) ? 1 : 0;
        p.RewardPending = s.HasFlag(State.Reward);
        while (p.YangBusy) p.EndYang();
        if (s.HasFlag(State.YangBusy)) p.BeginYang();
    }

    // the old lists, as they are in main (a window of the storage or of the sash is not in the table: they cannot be opened here)
    private static bool Old(PlayerEntity p, Activity what) => what switch
    {
        Activity.Trade => p.CanStartTrade,
        Activity.Storage => p.CanKeepTrade && p.Trade is null && p.Shop is null && p.PendingTrades == 0 && !p.RewardPending &&
                            p.OwnShop is null && p.Visiting is null, // PlayerUtils/StorageWindow.cs CanStart (CanKeepTrade has the yang)
        Activity.Market => !p.Dead && !p.MarketBusy && p.Trade is null && p.Shop is null && p.OwnShop is null && p.Visiting is null &&
                           p.PendingTrades == 0, // Market/MarketService.cs Gate
        Activity.Sort => p.CanStartTrade && p.Trade is null && p.PendingTrades == 0, // PlayerEntity.Sort.cs CanSortBag, gone
        Activity.Found => !p.YangBusy && p.Trade is null && p.Shop is null && p.OwnShop is null, // GuildFounding.cs
        Activity.Visit => p.CanKeepTrade && p.CurrentQuest is null && p.OwnShop is null, // ClickNpcHandler.cs
        Activity.Dungeon => p.CanStartTrade && !p.MarketBusy, // DungeonManager.cs, the list of the entry
        _ => throw new ArgumentOutOfRangeException(nameof(what)),
    };

    // where the new list is stricter than the old one, written out: the states that one flag alone makes (the others none)
    private static readonly Dictionary<Activity, State> Stricter = new()
    {
        [Activity.Trade] = State.MarketBusy | State.Trade | State.Pending | State.Reward,
        [Activity.Storage] = State.MarketBusy,
        [Activity.Market] = State.Dialog | State.Reward | State.YangBusy,
        [Activity.Sort] = State.MarketBusy | State.Reward,
        [Activity.Found] = State.MarketBusy | State.Visiting | State.Dialog | State.Pending | State.Reward,
        [Activity.Dungeon] = State.Trade | State.Pending | State.Reward,
        [Activity.Visit] = State.MarketBusy | State.Trade | State.NpcShop | State.Pending | State.Reward,
    };

    [Theory]
    [InlineData("Trade")]
    [InlineData("Storage")]
    [InlineData("Market")]
    [InlineData("Sort")]
    [InlineData("Found")]
    [InlineData("Visit")]
    [InlineData("Dungeon")]
    public void TheNewList_NeverAllowsWhatAnOldOneRefused_AndDiffersExactlyWhereTheTableSays(string name)
    {
        var what = Enum.Parse<Activity>(name);
        using var world = new TickWorld(mobs: 0, players: 1);
        var p = world.Players[0];
        world.Tick(0);

        var onlyNew = State.None; // the flags that alone make the new list refuse and the old one allow
        for (var bits = 0; bits < 512; bits++)
        {
            var state = (State)bits;
            Apply(p, state);
            var allowedOld = Old(p, what);
            var allowedNew = p.WhyNot(what) is null;
            if (allowedNew) allowedOld.Should().BeTrue($"{what} with {state}: the new list allows what the old one refused");
            if (allowedOld && !allowedNew && All.Any(f => state == f)) onlyNew |= state;
        }

        onlyNew.Should().Be(Stricter[what], $"{what}: the differences are the ones of the table in the PR");
    }

    [Fact]
    public void TheFirstReasonWins_InAFixedOrder()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var p = world.Players[0];
        world.Tick(0);

        Apply(p, State.Reward | State.Dialog | State.OwnShop | State.Trade | State.MarketBusy | State.YangBusy);
        p.WhyNot(Activity.Market)!.Value.Reason.Should().Be(Reason.MarketBusy);
        Apply(p, State.Reward | State.Dialog | State.OwnShop | State.Trade | State.YangBusy);
        p.WhyNot(Activity.Market)!.Value.Reason.Should().Be(Reason.YangBusy);
        Apply(p, State.Reward | State.Dialog | State.OwnShop | State.Trade);
        p.WhyNot(Activity.Market)!.Value.Reason.Should().Be(Reason.Trade);
        Apply(p, State.Reward | State.Dialog | State.OwnShop);
        p.WhyNot(Activity.Market)!.Value.Reason.Should().Be(Reason.Shop);
        Apply(p, State.Reward | State.Dialog);
        p.WhyNot(Activity.Market)!.Value.Reason.Should().Be(Reason.Dialog);
        p.WhyNot(Activity.Storage)!.Value.Reason.Should().Be(Reason.Pending, "the storage opens from the dialog of its own NPC");
        Apply(p, State.None);
        p.WhyNot(Activity.Market).Should().BeNull();
    }

    [Fact]
    public void ADeadPlayer_IsRefusedWithAText()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var p = world.Players[0];
        world.Tick(0);

        p.Damage(world.AnyMonster, Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, int.MaxValue);
        p.Dead.Should().BeTrue();
        var dead = p.WhyNot(Activity.Trade)!.Value;
        (dead.Reason, dead.Silent, dead.Text).Should().Be((Reason.Dead, false, Texts.Refusal.Dead));
    }

    [Fact]
    public void AHitAFewSecondsAgo_RefusesTheArenaAndATrade_NotTheMarket()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var p = world.Players[0];
        world.Tick(0);

        p.WhyNot(Activity.Arena).Should().BeNull();
        p.NoteFight();
        p.WhyNot(Activity.Arena)!.Value.Reason.Should().Be(Reason.Fight);
        p.WhyNot(Activity.OpenShop)!.Value.Reason.Should().Be(Reason.Fight);
        p.WhyNot(Activity.Trade)!.Value.Reason.Should().Be(Reason.Fight);
        p.WhyNot(Activity.Market).Should().BeNull("only the arena, the trade and the private shop ask for a quiet moment");
    }

    [Fact]
    public void ForTheArena_ARunningGuildWar_IsRefused()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var p = world.Players[0];
        world.Tick(0);
        var wars = Substitute.For<Pallasite.Game.GuildWars.IGuildWarRules>();
        wars.InWar(p).Returns(true);
        typeof(PvpManager).GetField("_wars", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(world.Get<PvpManager>(), wars);

        p.WhyNot(Activity.Arena)!.Value.Reason.Should().Be(Reason.War);
        p.WhyNot(Activity.Market).Should().BeNull();
    }

    [Fact]
    public void EveryReason_HasAText_AndOnlyTheFourWindowReasonsShareTheWindowOne()
    {
        var shareTheWindow = new[] { Reason.Shop, Reason.Storage, Reason.Sash, Reason.Dialog };
        foreach (var reason in Enum.GetValues<Reason>())
        {
            var text = new Refusal(reason).Text;
            if (reason == Reason.Gone) { text.Should().BeNull(); continue; }
            text.Should().NotBeNull($"{reason}");
            if (!shareTheWindow.Contains(reason)) text.Should().NotBeSameAs(Texts.Refusal.Window, $"{reason} has a text of its own");
        }

        Texts.Refusal.Duel.Should().BeSameAs(new Refusal(Reason.Duel).Text);
    }

    [Fact]
    public void ForTheArena_ADuel_IsRefused()
    {
        using var world = new TickWorld(mobs: 0, players: 2);
        var (a, b) = (world.Players[0], world.Players[1]);
        (a.Player.Id, b.Player.Id) = (1001, 1002); // the test world gives every player the same id
        world.Tick(0);
        var pvp = world.Get<PvpManager>();
        pvp.Request(a, b);
        pvp.Request(b, a);

        pvp.IsDueling(a).Should().BeTrue("the set-up is a duel");
        a.WhyNot(Activity.Arena)!.Value.Reason.Should().Be(Reason.Duel);
        b.WhyNot(Activity.Arena)!.Value.Reason.Should().Be(Reason.Duel);
        a.WhyNot(Activity.Market).Should().BeNull();
    }
}
