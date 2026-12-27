using AwesomeAssertions;
using Pallasite.API.Game;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>Mounting and dismounting (horse piece 2a): the number the rider carries, the state of the client, what is refused, and on foot after a leave</summary>
public sealed partial class HorseStateTests : IDisposable
{
    private readonly TickWorld _tick = new(0, 0);

    public void Dispose() => _tick.Dispose();

    private PlayerEntity Rider(byte level, uint id = 700)
    {
        var data = new Pallasite.API.Core.Models.PlayerData
        {
            Id = id, Name = "Rider" + id, PlayerClass = Pallasite.API.Game.Types.Players.EPlayerClassGendered.NINJA_FEMALE, PositionX = 40_000, PositionY = 40_000,
        };
        var connection = new FakeConnection(_tick.Get<IServerBase>()) { Packets = [] };
#pragma warning disable CA2000 // the world owns it
        var player = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<PlayerEntity>(_tick.Get<IServiceProvider>(), _tick.World, data, connection);
#pragma warning restore CA2000
        connection.Player = player;
        _tick.World.SpawnEntity(player);
        _tick.Tick();
        player.GiveHorse(level);
        connection.Packets!.Clear();
        return player;
    }

    private static FakeConnection Conn(PlayerEntity p) => (FakeConnection)p.Connection;

    [Fact]
    public void GettingOn_GivesTheNumberOfItsKind_ToHimAndTheOthers_AndTheClientTheState()
    {
        var player = Rider(25);

        player.GetOnHorse(anywhere: true).Should().BeNull();

        player.MountVnum.Should().Be(20107u);
        Conn(player).Packets!.OfType<CharacterUpdate>().Should().Contain(p => p.MountVnum == 20107u);
        Conn(player).Packets!.OfType<ChatOutcoming>().Should().Contain(m => m.Message == "horse_state 25 3 3");
    }

    [Fact]
    public void GettingOff_PutsHimOnFoot_AndHidesTheState()
    {
        var player = Rider(5);
        player.GetOnHorse(anywhere: true);
        Conn(player).Packets!.Clear();

        player.GetOffHorse();

        player.MountVnum.Should().Be(0u);
        Conn(player).Packets!.OfType<CharacterUpdate>().Should().Contain(p => p.MountVnum == 0u);
        Conn(player).Packets!.OfType<ChatOutcoming>().Should().Contain(m => m.Message == "hide_horse_state");
    }

    [Fact]
    public void WithoutAHorse_OnADeadOne_OrTired_HeStaysOnFoot()
    {
        var none = Rider(0);
        none.GetOnHorse(anywhere: true).Should().Be(Texts.Horse.None);

        var dead = Rider(3);
        dead.Player.HorseHealth = 0;
        dead.GetOnHorse(anywhere: true).Should().Be(Texts.Horse.Dead);

        var tired = Rider(3);
        tired.Player.HorseStamina = 0;
        tired.GetOnHorse(anywhere: true).Should().Be(Texts.Horse.Tired);
        tired.MountVnum.Should().Be(0u);
    }

    [Fact]
    public void LeavingTheGame_GetsHimOff_AndKeepsTheBars()
    {
        var player = Rider(1);
        player.GetOnHorse(anywhere: true);
        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromMinutes(12)); // half of 24 minutes

        player.GetOffHorse();

        player.Player.HorseOutSince.Should().BeNull();
        player.Player.HorseStamina.Should().BeInRange(HorseRules.Full / 2 - 20, HorseRules.Full / 2 + 20);
    }

    [Fact]
    public async Task TheKey_InTheSaddle_GetsHimOff_AndOnFootGetsHimOnAsync()
    {
        var player = Caller(5, 500, 729);
        player.RollInclusive = (_, _) => 1;
        player.CallHorse(out _).Should().BeNull(); // his own horse is mounted when it is out and near
        var ride = new HorseRideCommand();

        await ride.ExecuteAsync(new CommandContext(player));
        player.MountVnum.Should().Be(20101u);

        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(3));
        await ride.ExecuteAsync(new CommandContext(player));
        player.MountVnum.Should().Be(0u);
    }

    [Fact]
    public void InTheSaddle_TheMovementCheckAllowsTheSpeedOfTheHorse_OnFootItDoesNot()
    {
        var foot = Rider(5);
        foot.AcceptClientPosition(foot.PositionX + 2000, foot.PositionY).Should().BeTrue("the first step may use the burst");
        foot.AcceptClientPosition(foot.PositionX + 4000, foot.PositionY).Should().BeFalse("on foot the burst is spent");

        var rider = Rider(5);
        rider.GetOnHorse(anywhere: true);
        rider.AcceptClientPosition(rider.PositionX + 2000, rider.PositionY).Should().BeTrue();
        rider.AcceptClientPosition(rider.PositionX + 4000, rider.PositionY).Should().BeTrue("2.6 times the burst is not spent by 2000");
        rider.AcceptClientPosition(rider.PositionX + 6400, rider.PositionY).Should().BeFalse("one step above the speed of the horse is corrected");
    }

    /// <summary>In the saddle the armour of the four pieces is at least the horse's, plus 20 for a named horse; the stats are not summed with the horse's</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(30, false)]
    [InlineData(30, true)]
    public void MountedDefence_IsTheHorsesArmourAtLeast_AndTwentyMoreForANamedHorse(byte horse, bool named)
    {
        var rider = Rider(horse);
        if (named) rider.Player.HorseName = "Bolt";
        var foot = rider.GetPoint(EPoint.DEFENCE);
        var clock = (Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>();
        clock.Advance(TimeSpan.FromSeconds(10));
        rider.GetOnHorse(anywhere: true).Should().BeNull();

        var vit = rider.GetPoint(EPoint.HT); // the higher of his own and the horse's, never the sum
        vit.Should().Be((uint)HorseRules.Stats(horse).Vit);
        var expected = rider.GetPoint(EPoint.LEVEL) + (uint)Math.Floor(0.8 * vit) + (uint)HorseRules.Armour(horse) + (named ? 20u : 0u);
        rider.GetPoint(EPoint.DEFENCE).Should().Be(expected);

        clock.Advance(TimeSpan.FromSeconds(3));
        rider.TryGetOffHorse().Should().BeNull();
        rider.GetPoint(EPoint.DEFENCE).Should().Be(foot, "getting off gives it all back");
    }

    [Fact]
    public void TwoSecondsMustPass_BetweenGettingOnAndOff_InEitherOrder()
    {
        var rider = Rider(5);
        var clock = (Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>();
        clock.Advance(TimeSpan.FromSeconds(10));
        rider.GetOnHorse(anywhere: true).Should().BeNull();
        clock.Advance(TimeSpan.FromMilliseconds(1999));
        rider.TryGetOffHorse().Should().Be(Texts.Horse.TooSoon);
        rider.MountVnum.Should().NotBe(0u);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        rider.TryGetOffHorse().Should().BeNull();
        rider.GetOnHorse(anywhere: true).Should().Be(Texts.Horse.TooSoon);
        clock.Advance(TimeSpan.FromSeconds(2));
        rider.GetOnHorse(anywhere: true).Should().BeNull();
    }

    [Fact]
    public async Task TheStaffCommand_AboveThirty_AnswersWithAText_AndGivesNothingAsync()
    {
        var player = Rider(0);
        await new HorseCommand().ExecuteAsync(new CommandContext<HorseCommandOptions>(player, new HorseCommandOptions { Level = 31 }));

        player.Player.HorseLevel.Should().Be(0);
        Conn(player).Packets!.OfType<ChatOutcoming>().Should().Contain(m => m.Message.Contains('0', StringComparison.Ordinal) && m.Message.Contains("30", StringComparison.Ordinal));
    }

    [Fact]
    public void WhoDiesInTheSaddle_IsOffItAtTheDeath_AndTheOthersAreTold()
    {
        var rider = Rider(5);
        rider.GetOnHorse(anywhere: true);
        Conn(rider).Packets!.Clear();

        rider.Die();

        rider.MountVnum.Should().Be(0u);
        Conn(rider).Packets!.OfType<CharacterUpdate>().Should().Contain(p => p.MountVnum == 0u);
    }

    [Fact]
    public void AtNoStamina_TheHorseThrowsTheRiderOff_OnTheTick_AndHeCannotMountAtOnce()
    {
        var rider = Rider(1); // 24 minutes of riding
        rider.GetOnHorse(anywhere: true);
        var clock = (Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>();
        clock.Advance(TimeSpan.FromMinutes(23));
        _tick.Tick();
        rider.MountVnum.Should().NotBe(0u);

        clock.Advance(TimeSpan.FromMinutes(2));
        _tick.Tick();

        rider.MountVnum.Should().Be(0u);
        rider.Player.HorseStamina.Should().Be(0);
        rider.GetOnHorse(anywhere: true).Should().Be(Texts.Horse.Tired);
    }

    [Fact]
    public void InTheSaddle_TheTradeAndTheStorageAreRefused_AMatchOrADuelAreNotWhatTheHorseAsks()
    {
        var rider = Rider(5);
        rider.WhyNot(Activity.Trade).Should().BeNull();
        rider.GetOnHorse(anywhere: true);
        rider.WhyNot(Activity.Trade)!.Value.Reason.Should().Be(Reason.Mounted);
        rider.WhyNot(Activity.Storage)!.Value.Reason.Should().Be(Reason.Mounted);
        rider.WhyNot(Activity.Sort).Should().BeNull("the bag is his own");
        rider.WhyNot(Activity.Arena).Should().BeNull("the arena puts him off the horse: it does not refuse him");
    }

    [Fact]
    public void InTheSaddle_APrivateShopIsNotOpened()
    {
        var rider = Rider(5);
        rider.GetOnHorse(anywhere: true);
        Conn(rider).Packets!.Clear();

        Pallasite.Game.Shops.PrivateShop.TryOpen(rider, new Pallasite.API.Packets.PrivateShop.MyShopBuild(), new Pallasite.Game.Extensions.PrivateShopOptions()).Should().BeNull();

        Said(rider, Texts.PrivateShops.CannotOpen).Should().BeTrue();
    }

    [Fact]
    public void InTheSaddle_AnotherPlayerCannotBeAskedToTrade()
    {
        var rider = Rider(5);
        rider.GetOnHorse(anywhere: true);
        Conn(rider).Packets!.Clear();

        Pallasite.Game.PlayerUtils.Trade.Start(rider, Rider(5, 701));

        rider.Trade.Should().BeNull();
        Said(rider, Texts.Trade.CannotTradeNow).Should().BeTrue();
    }

    [Fact]
    public void InTheSaddle_TheShopOfAnNpcIsNotOpened()
    {
        var rider = Rider(5);
        rider.GetOnHorse(anywhere: true);
        Conn(rider).Packets!.Clear();
        var shop = new Pallasite.Game.World.Shop(_tick.Get<Pallasite.API.IItemManager>(), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        shop.Open(rider, 77);

        rider.Shop.Should().BeNull();
        Said(rider, Texts.Horse.NotInTheSaddle).Should().BeTrue();
    }

    [Fact]
    public void InTheSaddle_TheSashWindowIsNotOpened()
    {
        var rider = Rider(5);
        rider.GetOnHorse(anywhere: true);
        Conn(rider).Packets!.Clear();

        rider.SashWindow.Open(rider, NSubstitute.Substitute.For<Pallasite.API.Game.World.IEntity>(), false);

        rider.SashWindow.IsOpen.Should().BeFalse();
        Said(rider, Texts.Horse.NotInTheSaddle).Should().BeTrue();
    }

    [Fact]
    public void InTheSaddle_TheBlacksmithIsNotAsked()
    {
        var rider = Rider(5);
        rider.GetOnHorse(anywhere: true);
        Conn(rider).Packets!.Clear();

        rider.Refinement.OpenAtNpc(rider, NSubstitute.Substitute.For<Pallasite.API.Game.World.IEntity>(), new Pallasite.API.Core.Models.ItemInstance { ItemId = 1, Count = 1 });

        rider.Refinement.IsOpen.Should().BeFalse();
        Said(rider, Texts.Horse.NotInTheSaddle).Should().BeTrue();
    }

    [Fact]
    public void ABonusOfSpeed_CountsOnFoot_AndNotInTheSaddle()
    {
        var foot = Rider(5);
        foot.MovementSpeed = 250; // potions and skills
        foot.AcceptClientPosition(foot.PositionX + 2000, foot.PositionY).Should().BeTrue();
        foot.AcceptClientPosition(foot.PositionX + 4000, foot.PositionY).Should().BeTrue("with the bonus the burst is not spent by 4000 on foot");

        var rider = Rider(5, 702);
        rider.MovementSpeed = 250;
        rider.GetOnHorse(anywhere: true);
        rider.AcceptClientPosition(rider.PositionX + 2000, rider.PositionY).Should().BeTrue();
        rider.AcceptClientPosition(rider.PositionX + 4000, rider.PositionY).Should().BeTrue();
        rider.AcceptClientPosition(rider.PositionX + 6400, rider.PositionY).Should().BeFalse("in the saddle the bonus does not count: the same limit as without it");
    }

    [Fact]
    public void WhenTheLifeOfTheHorseRunsOut_ItThrowsTheRiderOff()
    {
        var rider = Rider(1);
        rider.Player.HorseHealth = 1;
        rider.Player.HorseOutMs = 6 * 3_600_000 - 60_000; // one minute of life left
        rider.GetOnHorse(anywhere: true).Should().BeNull();
        var clock = (Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>();
        clock.Advance(TimeSpan.FromSeconds(30));
        _tick.Tick();
        rider.MountVnum.Should().NotBe(0u);

        clock.Advance(TimeSpan.FromSeconds(31));
        _tick.Tick();

        rider.MountVnum.Should().Be(0u);
        Conn(rider).Packets!.OfType<ChatOutcoming>().Select(m => m.Message).Should().Contain(m => m.Is(Texts.Horse.Died, Language.En));
    }

    private static bool Said(PlayerEntity p, Text text) =>
        Conn(p).Packets!.OfType<ChatOutcoming>().Any(m => m.Message.Is(text, Language.En));

    [Fact]
    public void GettingOff_CutsTheBudgetToWhatAWalkerMayHave_AtOnce()
    {
        var rider = Rider(5);
        rider.GetOnHorse(anywhere: true);
        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(3));
        rider.TryGetOffHorse().Should().BeNull();

        rider.AcceptClientPosition(rider.PositionX + 2000, rider.PositionY).Should().BeTrue("the first step of a full walker's burst");
        rider.AcceptClientPosition(rider.PositionX + 4000, rider.PositionY).Should().BeFalse("not the budget of the saddle: it was cut when he got off");
    }

    [Theory]
    [InlineData(0, 500, false)]
    [InlineData(1, 500, true)]
    [InlineData(1, 1500, false)]
    [InlineData(2, 2000, true)]
    public void TheToggleGap_IsAtLeastOneSecondAndCoversTheGraceOfAStep(int toggle, int grace, bool valid) =>
        new Pallasite.Game.Extensions.HorseOptions { ToggleSeconds = toggle, StepGraceMs = grace }.IsValid.Should().Be(valid);

    private static Pallasite.Game.Extensions.HorseOptions OptionsOf(PlayerEntity p) =>
        (Pallasite.Game.Extensions.HorseOptions)typeof(PlayerEntity).GetField("_horse", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(p)!;

    [Fact]
    public void InACopy_ThereIsNoHorse_ButInAVillageWithAKeptPlaceThereIs()
    {
        var rider = Rider(5);
        var copy = _tick.World.MakeCopy("test_map", 10)!;
        rider.CopyPlace = new Pallasite.Game.World.Place(rider.Player.Id, copy, (rider.PositionX, rider.PositionY), (0, 0));

        rider.GetOnHorse(anywhere: true).Should().BeNull("he stands in a village and only keeps a place for a return");
        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(3));
        rider.GetOffHorse();
        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(3));

        rider.Map = copy;
        rider.GetOnHorse(anywhere: true).Should().Be(Texts.Horse.NotHere);
    }

    [Fact]
    public void MountAfterAPvpHit_AtZeroMountsAtOnce_AtFiveRefusesUntilFive_AMonsterDoesNotCount()
    {
        var rider = Rider(5);
        var clock = (Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>();
        rider.NotePvpHit();
        rider.GetOnHorse(anywhere: true).Should().BeNull("0 by default: mounts right after a hit");
        clock.Advance(TimeSpan.FromSeconds(3));
        rider.GetOffHorse();
        clock.Advance(TimeSpan.FromSeconds(3));

        OptionsOf(rider).MountAfterPvpHitSeconds = 5;
        rider.NotePvpHit();
        clock.Advance(TimeSpan.FromSeconds(4));
        rider.GetOnHorse(anywhere: true).Should().Be(Texts.Horse.AfterPvp);
        clock.Advance(TimeSpan.FromSeconds(1));
        rider.GetOnHorse(anywhere: true).Should().BeNull();
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 2)]
    public void TheCoatOfTheHorse_SaysNoGuildMemberOrLeader(bool inAGuild, bool leads, uint coat)
    {
        var rider = Rider(5);
        if (inAGuild)
            typeof(PlayerEntity).GetProperty("Guild")!.SetValue(rider, new Pallasite.API.Game.Guild.GuildData { Id = 4, OwnerId = leads ? rider.Player.Id : 999 });

        rider.GetOnHorse(anywhere: true);

        rider.MountVnum.Should().Be(20101u + 3 * 0 + coat);
    }

    [Fact]
    public void AtTheMount_TheRiderGetsTheSpeedOfTheSaddle_AndTheBarsAreSentAgainWhenOneChanges()
    {
        var rider = Rider(1); // 24 minutes of riding
        rider.GetOnHorse(anywhere: true).Should().BeNull();
        var lines = () => Conn(rider).Packets!.OfType<ChatOutcoming>().Select(m => m.Message).ToList();
        lines().Should().Contain("horse_speed 260");
        lines().Count(l => l.StartsWith("horse_state", StringComparison.Ordinal)).Should().Be(1);

        var clock = (Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>();
        clock.Advance(TimeSpan.FromMinutes(2));
        _tick.Tick();
        lines().Count(l => l.StartsWith("horse_state", StringComparison.Ordinal)).Should().Be(1, "no bar changed level in two minutes");

        clock.Advance(TimeSpan.FromMinutes(6)); // below 70 % of the stamina
        _tick.Tick();
        lines().Should().Contain("horse_state 1 3 2");
    }

    [Fact]
    public void PutIntoACopy_WhileRiding_HeStandsOnFoot_OnHisScreenAndOnAnothers()
    {
        var rider = Rider(5);
        var watcher = Rider(5, 701);
        rider.GetOnHorse(anywhere: true).Should().BeNull();
        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(3));
        Conn(rider).Packets!.Clear();
        Conn(watcher).Packets!.Clear();
        var copy = _tick.World.MakeCopy("test_map", 10)!;

        _tick.World.Enter(rider.Player.Id, copy, (rider.PositionX, rider.PositionY), (40_000, 40_000)).Should().NotBeNull();

        rider.MountVnum.Should().Be(0u);
        Conn(rider).Packets!.OfType<CharacterUpdate>().Should().Contain(p => p.Vid == rider.Vid && p.MountVnum == 0u);
        Conn(watcher).Packets!.OfType<CharacterUpdate>().Should().Contain(p => p.Vid == rider.Vid && p.MountVnum == 0u);
        Conn(rider).Packets!.OfType<ChatOutcoming>().Should().Contain(m => m.Message == "hide_horse_state");
        rider.Player.HorseOutSince.Should().BeNull("the horse went home as at a normal dismount");
        rider.Player.HorseStamina.Should().BeLessThan(3000, "the bars are kept as they were when he got off");

        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(3));
        rider.Map = copy; // the spawn on the copy is the next tick's work: he is inside it now
        rider.GetOnHorse(anywhere: true).Should().Be(Texts.Horse.NotHere);
    }

    private const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

    public static TheoryData<string> OpenThings => ["shop", "ownshop", "visiting", "trade", "storage", "sash", "refine", "pending", "reward"];

    [Theory]
    [MemberData(nameof(OpenThings))]
    public void WhileSomethingIsOpen_HeCannotGetOn_AndWhenItIsClosedHeCan(string thing)
    {
        var rider = Rider(5);
        object Fake(Type t) => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);
        Action open = thing switch
        {
            "shop" => () => rider.Shop = NSubstitute.Substitute.For<Pallasite.API.IShop>(),
            "ownshop" => () => rider.OwnShop = (Pallasite.Game.Shops.PrivateShop)Fake(typeof(Pallasite.Game.Shops.PrivateShop)),
            "visiting" => () => rider.Visiting = (Pallasite.Game.Shops.PrivateShop)Fake(typeof(Pallasite.Game.Shops.PrivateShop)),
            "trade" => () => rider.Trade = (Pallasite.Game.PlayerUtils.Trade)Fake(typeof(Pallasite.Game.PlayerUtils.Trade)),
            "storage" => () => rider.Storage.GetType().GetField("_state", Private)!.SetValue(rider.Storage, Enum.ToObject(rider.Storage.GetType().GetField("_state", Private)!.FieldType, 1)),
            "sash" => () => rider.SashWindow.GetType().GetField("_npc", Private)!.SetValue(rider.SashWindow, NSubstitute.Substitute.For<Pallasite.API.Game.World.IEntity>()),
            "refine" => () => rider.Refinement.GetType().GetField("_offer", Private)!.SetValue(rider.Refinement, Fake(rider.Refinement.GetType().GetField("_offer", Private)!.FieldType)),
            "pending" => () => rider.PendingTrades = 1,
            _ => () => rider.RewardPending = true,
        };
        Action close = thing switch
        {
            "shop" => () => rider.Shop = null,
            "ownshop" => () => rider.OwnShop = null,
            "visiting" => () => rider.Visiting = null,
            "trade" => () => rider.Trade = null,
            "storage" => () => rider.Storage.GetType().GetField("_state", Private)!.SetValue(rider.Storage, Enum.ToObject(rider.Storage.GetType().GetField("_state", Private)!.FieldType, 0)),
            "sash" => () => rider.SashWindow.GetType().GetField("_npc", Private)!.SetValue(rider.SashWindow, null),
            "refine" => () => rider.Refinement.GetType().GetField("_offer", Private)!.SetValue(rider.Refinement, null),
            "pending" => () => rider.PendingTrades = 0,
            _ => () => rider.RewardPending = false,
        };

        open();
        rider.GetOnHorse(anywhere: true).Should().NotBeNull(thing + " is open: no horse");
        rider.MountVnum.Should().Be(0u);

        close();
        rider.GetOnHorse(anywhere: true).Should().BeNull("closed again");
    }

    [Fact]
    public void InTheSaddle_AnotherPlayersPrivateShopIsNotVisited_AndTheMarketIsNotAskedToStop()
    {
        var rider = Rider(5);
        rider.GetOnHorse(anywhere: true);
        rider.WhyNot(Activity.Visit)!.Value.Reason.Should().Be(Reason.Mounted);
        rider.WhyNot(Activity.Market).Should().BeNull("the market is allowed everywhere, the saddle included");
    }

    private PlayerEntity Hirer(uint level, uint gold, uint id)
    {
        var p = Rider(0, id);
        p.SetPoint(Pallasite.API.Game.Types.Entities.EPoint.LEVEL, level);
        p.SetPoint(Pallasite.API.Game.Types.Entities.EPoint.GOLD, gold);
        return p;
    }

    private TimeSpan ClockAdvance(TimeSpan by)
    {
        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(by);
        return by;
    }

    [Fact]
    public void TheTicket_AtLevelNine_IsRefused_AtTen_PaysAndRides_AndRidesForTenMinutes()
    {
        var nine = Hirer(9, 5_000, 710);
        nine.HireHorse(out var level).Should().Be(Texts.Horse.TicketLevel);
        level.Should().Be(10);
        nine.Player.Gold.Should().Be(5_000u);
        nine.MountVnum.Should().Be(0u);

        var ten = Hirer(10, 5_000, 711);
        ten.HireHorse(out _).Should().BeNull();
        ten.Player.Gold.Should().Be(3_000u, "the ticket costs 2,000");
        ten.MountVnum.Should().Be(20101u);
        Conn(ten).Packets!.OfType<ChatOutcoming>().Should().Contain(m => m.Message == "horse_state 1 3 3").And.NotContain(m => m.Message.StartsWith("horse_state 0", StringComparison.Ordinal));

        ClockAdvance(TimeSpan.FromMinutes(9));
        _tick.Tick();
        ten.MountVnum.Should().NotBe(0u, "nine minutes in");

        ClockAdvance(TimeSpan.FromMinutes(2));
        _tick.Tick();
        ten.MountVnum.Should().Be(0u, "off after ten minutes");
        ten.GetOnHorse(anywhere: true).Should().Be(Texts.Horse.None, "the ticket is over");
    }

    [Fact]
    public void TwoClicks_ChargeOneTicket_AndWithoutYangOrWithAHorseOfHisOwnNothingIsTaken()
    {
        var p = Hirer(12, 2_500, 712);
        p.HireHorse(out _).Should().BeNull();
        ClockAdvance(TimeSpan.FromSeconds(3));
        p.GetOffHorse();
        ClockAdvance(TimeSpan.FromSeconds(3));
        p.HireHorse(out var minutes).Should().Be(Texts.Horse.TicketHeld);
        minutes.Should().BeInRange(1, 10);
        p.Player.Gold.Should().Be(500u, "charged once");

        var poor = Hirer(12, 1_999, 713);
        poor.HireHorse(out var price).Should().Be(Texts.Horse.TicketNoYang);
        (price, poor.Player.Gold).Should().Be((2000, 1_999u));

        var owner = Rider(5, 703);
        owner.SetPoint(Pallasite.API.Game.Types.Entities.EPoint.LEVEL, 30);
        owner.SetPoint(Pallasite.API.Game.Types.Entities.EPoint.GOLD, 9_000);
        owner.HireHorse(out _).Should().Be(Texts.Horse.TicketOwn);
        owner.Player.Gold.Should().Be(9_000u);
    }

    /// <summary>A refusal of the mount is asked before the yang is taken: the pause after a hit between players leaves the ticket unsold</summary>
    [Fact]
    public void TheTicket_IsNotSold_WhenTheMountWouldBeRefused()
    {
        var p = Hirer(12, 5_000, 714);
        OptionsOf(p).MountAfterPvpHitSeconds = 5;
        p.NotePvpHit();

        p.HireHorse(out _).Should().Be(Texts.Horse.AfterPvp);

        p.Player.Gold.Should().Be(5_000u);
        p.Hired.Should().BeFalse();
    }

    // the called horse (piece 6)

    private PlayerEntity Caller(byte horse, int sp, uint id)
    {
        var p = Rider(horse, id);
        p.Mana = sp;
        return p;
    }

    private bool HorseOnTheMap(PlayerEntity p) => p.CalledHorse is { } h && _tick.World.GetMapAt(0, 0)!.Entities.Contains(h);

    /// <summary>The dice at 10 %: 50 refuses and 5 comes; the SP goes both times, 100 for a beginner's horse; the seal is not used up</summary>
    [Fact]
    public void TheSeal_CostsSpWhetherItComesOrNot_AndTheChanceIsTenPercentWithoutTheSkill()
    {
        var p = Caller(5, 500, 720);
        p.RollInclusive = (_, _) => 50;

        p.CallHorse(out _).Should().Be(Texts.Horse.DidNotCome);
        p.Mana.Should().Be(400);
        p.CalledHorse.Should().BeNull();

        p.RollInclusive = (_, _) => 10; // the chance is 10: this comes
        p.CallHorse(out _).Should().BeNull();
        p.Mana.Should().Be(300);
        _tick.Tick();
        HorseOnTheMap(p).Should().BeTrue();
        p.CallHorse(out _).Should().Be(Texts.Horse.Here, "one at a time, and nothing is paid");
        p.Mana.Should().Be(300);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 15)]
    [InlineData(5, 52)]
    [InlineData(10, 100)]
    public void TheChance_FollowsTheSkill(int skill, int percent) => HorseRules.CallChance(skill).Should().Be(percent);

    [Theory]
    [InlineData(1, 100)]
    [InlineData(15, 200)]
    [InlineData(30, 300)]
    public void TheCost_FollowsTheKind(byte level, int sp) => HorseRules.CallCost(level).Should().Be(sp);

    [Fact]
    public void WithoutTheSp_OrAHorse_OrDeadOrTired_NothingComes()
    {
        var poor = Caller(15, 199, 721);
        poor.CallHorse(out var need).Should().Be(Texts.Horse.NoSp);
        (need, poor.Mana).Should().Be((200, 199));

        Caller(0, 500, 722).CallHorse(out _).Should().Be(Texts.Horse.None);
        var dead = Caller(5, 500, 723);
        dead.Player.HorseHealth = 0;
        dead.CallHorse(out _).Should().Be(Texts.Horse.Dead);
        dead.Mana.Should().Be(500);
    }

    /// <summary>It stands still while he stands, walks when he is more than 3 m away, and is put beside him when he is carried far off</summary>
    [Fact]
    public void TheHorse_Follows_AndIsPutBesideHimWhenFarBehind()
    {
        var p = Caller(5, 500, 724);
        p.RollInclusive = (_, _) => 1;
        p.CallHorse(out _).Should().BeNull();
        _tick.Tick();
        var horse = p.CalledHorse!;
        var (x, y) = (horse.PositionX, horse.PositionY);
        _tick.Tick();
        (horse.PositionX, horse.PositionY).Should().Be((x, y), "the owner stands: nothing moves");

        p.PositionX += 1000;
        _tick.Tick();
        _tick.Tick(600);
        horse.TargetPositionX.Should().BeInRange(p.PositionX - 200, p.PositionX, "it walks to a point 1.5 m short of him");

        p.PositionX += 6000;
        _tick.Tick();
        Math.Abs(horse.PositionX - p.PositionX).Should().BeLessThan(300, "put beside him, not run across the map");
    }

    [Fact]
    public void TheHorse_GoesHome_WhenHeMounts_AMapChangesOrACopyTakesHim()
    {
        var p = Caller(5, 900, 725);
        p.RollInclusive = (_, _) => 1;
        p.CallHorse(out _).Should().BeNull();
        _tick.Tick();
        p.GetOnHorse(anywhere: true).Should().BeNull();
        p.CalledHorse.Should().BeNull("mounted: the horse is under him");
        _tick.Tick();
        HorseOnTheMap(p).Should().BeFalse();

        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(3));
        p.GetOffHorse();
        p.CallHorse(out _).Should().BeNull();
        var copy = _tick.World.MakeCopy("test_map", 10)!;
        _tick.World.Enter(p.Player.Id, copy, (p.PositionX, p.PositionY), (40_000, 40_000)).Should().NotBeNull();
        p.CalledHorse.Should().BeNull("a copy takes no horse");

        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(3));
        var q = Caller(5, 900, 726);
        q.RollInclusive = (_, _) => 1;
        q.CallHorse(out _).Should().BeNull();
        q.Die();
        q.CalledHorse.Should().BeNull("the dead call no horse along");
    }

    /// <summary>Nobody hits it, targets it with a skill or walks into it: the attack handler and the skills' check ignore it</summary>
    [Fact]
    public void TheHorse_CannotBeHurt()
    {
        var p = Caller(5, 500, 727);
        p.RollInclusive = (_, _) => 1;
        p.CallHorse(out _).Should().BeNull();
        _tick.Tick();

        p.CanHurt(p.CalledHorse!).Should().BeFalse();
    }

    /// <summary>His own horse is mounted only when it is out and within 3 m; the staff's way (and the ticket) need none</summary>
    [Fact]
    public void TheKey_MountsOnlyAHorseThatIsOutAndNear()
    {
        var p = Caller(5, 500, 728);
        p.GetOnHorse().Should().Be(Texts.Horse.CallFirst);

        p.RollInclusive = (_, _) => 1;
        p.CallHorse(out _).Should().BeNull();
        _tick.Tick();
        p.PositionX += 1000; // he walks off, the horse is still where it was
        p.GetOnHorse().Should().Be(Texts.Horse.TooFar);
        p.MountVnum.Should().Be(0u);

        p.PositionX -= 900; // 1 m from where the horse stands
        p.GetOnHorse().Should().BeNull();
        p.MountVnum.Should().NotBe(0u);
        p.CalledHorse.Should().BeNull("under him now");
    }

    private bool AnyHorseOnTheMap() => _tick.World.GetMapAt(0, 0)!.Entities.OfType<HorseEntity>().Any();

    [Fact]
    public void AHorseSentAwayBeforeTheMapTakesItIn_NeverEntersTheMap()
    {
        var sent = Caller(5, 500, 740);
        sent.RollInclusive = (_, _) => 1;
        sent.CallHorse(out _).Should().BeNull();
        sent.DismissHorse(); // the key, a logout, a warp or a death: the spawn is still queued
        _tick.Tick();
        AnyHorseOnTheMap().Should().BeFalse();

        var mounted = Caller(5, 500, 741);
        mounted.RollInclusive = (_, _) => 1;
        mounted.CallHorse(out _).Should().BeNull();
        mounted.GetOnHorse(anywhere: true).Should().BeNull(); // mounting sends the called one home
        _tick.Tick();
        AnyHorseOnTheMap().Should().BeFalse();
    }

    [Fact]
    public void TheSeal_CallsAgainOnlyAfterThePause_AndSaysSo()
    {
        var p = Caller(5, 900, 742);
        p.RollInclusive = (_, _) => 1;
        p.CallHorse(out _).Should().BeNull();
        _tick.Tick();
        p.DismissHorse();
        p.CallHorse(out _).Should().Be(Texts.Horse.CallWait);
        p.Mana.Should().Be(900 - HorseRules.CallCost(5), "a refused call costs nothing");

        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(4));
        _tick.Tick();
        p.CallHorse(out _).Should().BeNull();
    }

    [Fact]
    public void AFood_GivesBackOnePoint_AndStartsTheHoursAgain_ButNotToADeadOrAFullHorse()
    {
        var o = new Pallasite.Game.Extensions.HorseOptions();
        var now = new DateTime(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var p = new Pallasite.API.Core.Models.PlayerData { HorseLevel = 5, HorseHealth = 3, HorseOutMs = 5 * 3_600_000 };
        HorseRules.Health(p, now, o).Should().Be(3);

        HorseRules.Feed(p, now, o).Should().BeTrue();
        HorseRules.Health(p, now, o).Should().Be(4);
        p.HorseOutMs.Should().Be(0, "the six hours start again");

        HorseRules.Feed(p, now, o).Should().BeTrue("4 of 8 points is not full yet");
    }

    [Fact]
    public void AHorseAtFullHealth_AndADeadOne_RefuseFood_AndOnlyTheHerbOfItsKindRevives()
    {
        var o = new Pallasite.Game.Extensions.HorseOptions();
        var now = new DateTime(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var full = new Pallasite.API.Core.Models.PlayerData { HorseLevel = 5, HorseHealth = HorseRules.MaxHealth(5) };
        HorseRules.Feed(full, now, o).Should().BeFalse();

        var dead = new Pallasite.API.Core.Models.PlayerData { HorseLevel = 15, HorseHealth = 0 };
        HorseRules.Feed(dead, now, o).Should().BeFalse("only the herb brings it back");
        HorseRules.Revive(dead);
        HorseRules.Health(dead, now, o).Should().Be(HorseRules.MaxHealth(15));
        dead.HorseStamina.Should().Be(HorseRules.Full);

        (HorseRules.FoodOf(5), HorseRules.FoodOf(15), HorseRules.FoodOf(30)).Should().Be((50054u, 50055u, 50056u));
        (HorseRules.HerbOf(5), HorseRules.HerbOf(15), HorseRules.HerbOf(30)).Should().Be((50057u, 50058u, 50059u));
    }

    [Fact]
    public async Task TheWrongFood_IsRefused_AndTheKeyWithNoFoodSaysSoAsync()
    {
        var p = Caller(5, 500, 731); // a beginner's horse: the hay is its food
        p.Player.HorseHealth = 3;
        var carrot = new Pallasite.API.Core.Models.ItemInstance { ItemId = 50055, Count = 1 };
        (await p.FeedHorseAsync(carrot)).Should().Be(Texts.Horse.WrongFood);
        (await p.FeedHorseAsync(null)).Should().Be(Texts.Horse.NoFood);

        p.Player.HorseHealth = HorseRules.MaxHealth(5);
        (await p.FeedHorseAsync(null)).Should().Be(Texts.Horse.NotHungry);
    }

    [Fact]
    public void TheCalledHorse_StarvesWhenItsHoursRunOut_AndGoesHome()
    {
        var p = Caller(5, 500, 732);
        p.Player.HorseHealth = 1;
        p.Player.HorseOutMs = 6 * 3_600_000 - 60_000; // a minute of life left
        p.RollInclusive = (_, _) => 1;
        p.CallHorse(out _).Should().BeNull();
        _tick.Tick();
        var clock = (Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>();
        clock.Advance(TimeSpan.FromSeconds(30));
        _tick.Tick();
        p.CalledHorse.Should().NotBeNull();

        clock.Advance(TimeSpan.FromSeconds(31));
        _tick.Tick();

        p.CalledHorse.Should().BeNull();
        Said(p, Texts.Horse.Died).Should().BeTrue();
        p.GetOnHorse(anywhere: true).Should().Be(Texts.Horse.Dead);
    }

    [Fact]
    public void ASavedTicketRow_GivesBackNoMoreThanATicketLasts()
    {
        var o = new Pallasite.Game.Extensions.HorseOptions { TicketSeconds = 600 };
        PlayerEntity.HiredSecondsLeft(120, o).Should().Be(120);
        PlayerEntity.HiredSecondsLeft(100_000, o).Should().Be(600);
        PlayerEntity.HiredSecondsLeft(0, o).Should().Be(1);
    }

    [Fact]
    public void TheFirstHorseOptions_AreValid_AndTheSealIsOfTheKindOfTheLevel()
    {
        new Pallasite.Game.Extensions.HorseOptions { SealHours = 100_000 }.IsValid.Should().BeFalse("hours times 3600 overflows");
        new Pallasite.Game.Extensions.HorseOptions { FirstTestMinutes = 1_000_000 }.IsValid.Should().BeFalse("minutes times 60 overflows");
        new Pallasite.Game.Extensions.HorseOptions { FirstPrice = int.MaxValue }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions().IsValid.Should().BeTrue();
        new Pallasite.Game.Extensions.HorseOptions { ManualWaitMinHours = 30, ManualWaitMaxHours = 18 }.IsValid.Should().BeFalse("the wait pair is in order");
        new Pallasite.Game.Extensions.HorseOptions { ManualWaitMinHours = -1 }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions { ManualWaitMaxHours = 100_000 }.IsValid.Should().BeFalse("hours times 3600 overflows");
        new Pallasite.Game.Extensions.HorseOptions { ManualChance = 101 }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions { ManualChance = -1 }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions { ManualMinLevel = 0 }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions { ManualMinLevel = 121 }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions { ManualMaxPoints = 0 }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions { FirstTestKills = 0 }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions { FirstTestMinutes = 0 }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions { FirstPrice = -1 }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions { SealHours = -1 }.IsValid.Should().BeFalse();
        new Pallasite.Game.Extensions.HorseOptions { FirstLevel = 0 }.IsValid.Should().BeFalse();
        HorseRules.SealOf(1).Should().Be(50051u);
        HorseRules.SealOf(15).Should().Be(50052u);
        HorseRules.SealOf(30).Should().Be(50053u);
    }

    /// <summary>
    /// The life of a horse is the time it is outside, counted once: beside him or under him, and nothing at home. The two readings of getting
    /// off are settled here: the clock stops there, because the horse goes home (as when he sends it away, warps or logs out)
    /// </summary>
    [Fact]
    public void TheLifeLost_IsTheTimeOutside_CountedOnce_ThroughCallRideGetOffCallAndSendAway()
    {
        var p = Caller(5, 500, 740);
        p.RollInclusive = (_, _) => 1;
        const int Hour = 3_600_000;
        p.CallHorse(out _).Should().BeNull(); // out: the clock runs
        ClockAdvance(TimeSpan.FromHours(1));
        _tick.Tick();
        p.CalledHorse.Should().NotBeNull();

        p.GetOnHorse(anywhere: true).Should().BeNull(); // under him, the same clock goes on
        p.CalledHorse.Should().BeNull();
        ClockAdvance(TimeSpan.FromMinutes(10));
        _tick.Tick();
        p.TryGetOffHorse().Should().BeNull();
        p.Player.HorseOutSince.Should().BeNull("the horse is home: the clock stopped");
        p.Player.HorseOutMs.Should().Be(Hour + 10 * 60_000);

        ClockAdvance(TimeSpan.FromHours(5)); // at home: nothing counts
        _tick.Tick();
        HorseRules.Health(p.Player, ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).GetUtcNow().UtcDateTime, p.HorseOptions).Should().Be(8);

        p.CallHorse(out _).Should().BeNull();
        ClockAdvance(TimeSpan.FromHours(2)); // a total of 3 h 10 min
        _tick.Tick();
        p.DismissHorse(); // sent away; a warp and a logout do the same
        p.Player.HorseOutMs.Should().Be(3 * Hour + 10 * 60_000);
        p.Player.HorseHealth.Should().Be(8);

        ClockAdvance(TimeSpan.FromSeconds(10));
        p.CallHorse(out _).Should().BeNull();
        ClockAdvance(TimeSpan.FromHours(3)); // 6 h 10 min: one point gone, ten minutes toward the next
        _tick.Tick();
        p.DismissHorse();
        (p.Player.HorseHealth, p.Player.HorseOutMs).Should().Be((7, 10 * 60_000));
    }

    [Fact]
    public void ACalledHorse_IsOnTheSavedRowAtOnce_SoACrashGivesNoLifeBack()
    {
        var p = Caller(5, 500, 741);
        p.RollInclusive = (_, _) => 1;
        p.CallHorse(out _).Should().BeNull();
        p.Player.HorseOutSince.Should().NotBeNull();
        p.SavePlayerSnapshot();
        p.Player.HorseOutSince.Should().NotBeNull("the row says it is outside: the login counts to the last save");
    }

    [Fact]
    public async Task OnAHiredHorse_FoodIsRefusedAsHired_AndHisOwnLosesNothingAsync()
    {
        var p = Hirer(12, 5_000, 742);
        p.HireHorse(out _).Should().BeNull();
        p.Player.HorseLevel = 12; // an own horse he is not riding
        p.Player.HorseHealth = 5;
        (await p.FeedHorseAsync(null)).Should().Be(Texts.Horse.HiredHorse);
        ClockAdvance(TimeSpan.FromMinutes(5));
        _tick.Tick();
        p.Player.HorseHealth.Should().Be(5);
        Said(p, Texts.Horse.Died).Should().BeFalse();
    }

    /// <summary>A called horse's step carries the 32-bit wire time, which wraps after 2^32 ms of uptime; it stopped at uint.MaxValue</summary>
    [Fact]
    public void AHorsesStep_CarriesTheWrappedTime()
    {
        var p = Caller(5, 500, 731);
        p.RollInclusive = (_, _) => 1;
        p.CallHorse(out _).Should().BeNull();
        _tick.Tick();
        var horse = p.CalledHorse!;
        Conn(p).Packets!.Clear();
        _tick.NextContext((1L << 32) + 1000 - _tick.Get<Pallasite.API.Core.Timekeeping.ServerClock>().Elapsed.TotalMilliseconds);

        horse.Goto(horse.PositionX + 300, horse.PositionY, _tick.Now);

        ((long)Conn(p).Packets!.OfType<CharacterMoveOut>().Last(m => m.Vid == horse.Vid).Time).Should().BeCloseTo(1000, 1);
    }
}
