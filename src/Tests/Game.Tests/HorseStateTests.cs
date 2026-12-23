using AwesomeAssertions;
using Pallasite.API.Game;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>Mounting and dismounting (horse piece 2a): the number the rider carries, the state of the client, what is refused, and on foot after a leave</summary>
public sealed class HorseStateTests : IDisposable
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

        player.GetOnHorse().Should().BeNull();

        player.MountVnum.Should().Be(20107u);
        Conn(player).Packets!.OfType<CharacterUpdate>().Should().Contain(p => p.MountVnum == 20107u);
        Conn(player).Packets!.OfType<ChatOutcoming>().Should().Contain(m => m.Message == "horse_state 2 3 3");
    }

    [Fact]
    public void GettingOff_PutsHimOnFoot_AndHidesTheState()
    {
        var player = Rider(5);
        player.GetOnHorse();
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
        none.GetOnHorse().Should().Be(Texts.Horse.None);

        var dead = Rider(3);
        dead.Player.HorseHealth = 0;
        dead.GetOnHorse().Should().Be(Texts.Horse.Dead);

        var tired = Rider(3);
        tired.Player.HorseStamina = 0;
        tired.GetOnHorse().Should().Be(Texts.Horse.Tired);
        tired.MountVnum.Should().Be(0u);
    }

    [Fact]
    public void LeavingTheGame_GetsHimOff_AndKeepsTheBars()
    {
        var player = Rider(1);
        player.GetOnHorse();
        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromMinutes(12)); // half of 24 minutes

        player.GetOffHorse();

        player.Player.HorseOutSince.Should().BeNull();
        player.Player.HorseStamina.Should().BeInRange(HorseRules.Full / 2 - 20, HorseRules.Full / 2 + 20);
    }

    [Fact]
    public async Task TheKey_InTheSaddle_GetsHimOff_AndOnFootGetsHimOnAsync()
    {
        var player = Rider(5);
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
        rider.GetOnHorse();
        rider.AcceptClientPosition(rider.PositionX + 2000, rider.PositionY).Should().BeTrue();
        rider.AcceptClientPosition(rider.PositionX + 4000, rider.PositionY).Should().BeTrue("2.6 times the burst is not spent by 2000");
        rider.AcceptClientPosition(rider.PositionX + 6400, rider.PositionY).Should().BeFalse("one step above the speed of the horse is corrected");
    }

    [Fact]
    public void GettingOff_KeepsTheSpeedOfTheSaddleForTheStepUnderWay_AndNotMuchLonger()
    {
        var rider = Rider(5);
        rider.GetOnHorse();
        var clock = (Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>();
        clock.Advance(TimeSpan.FromSeconds(3));
        rider.TryGetOffHorse().Should().BeNull();
        rider.AcceptClientPosition(rider.PositionX + 2000, rider.PositionY).Should().BeTrue();
        rider.AcceptClientPosition(rider.PositionX + 4000, rider.PositionY).Should().BeTrue("the step under way from the saddle");

        clock.Advance(TimeSpan.FromSeconds(1));
        rider.AcceptClientPosition(rider.PositionX + 6000, rider.PositionY).Should().BeFalse("a moment later it is the speed on foot");
    }

    [Fact]
    public void TwoSecondsMustPass_BetweenGettingOnAndOff_InEitherOrder()
    {
        var rider = Rider(5);
        var clock = (Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>();
        clock.Advance(TimeSpan.FromSeconds(10));
        rider.GetOnHorse().Should().BeNull();
        clock.Advance(TimeSpan.FromMilliseconds(1999));
        rider.TryGetOffHorse().Should().Be(Texts.Horse.TooSoon);
        rider.MountVnum.Should().NotBe(0u);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        rider.TryGetOffHorse().Should().BeNull();
        rider.GetOnHorse().Should().Be(Texts.Horse.TooSoon);
        clock.Advance(TimeSpan.FromSeconds(2));
        rider.GetOnHorse().Should().BeNull();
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
        rider.GetOnHorse();
        Conn(rider).Packets!.Clear();

        rider.Die();

        rider.MountVnum.Should().Be(0u);
        Conn(rider).Packets!.OfType<CharacterUpdate>().Should().Contain(p => p.MountVnum == 0u);
    }

    [Fact]
    public void AtNoStamina_TheHorseThrowsTheRiderOff_OnTheTick_AndHeCannotMountAtOnce()
    {
        var rider = Rider(1); // 24 minutes of riding
        rider.GetOnHorse();
        var clock = (Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>();
        clock.Advance(TimeSpan.FromMinutes(23));
        _tick.Tick();
        rider.MountVnum.Should().NotBe(0u);

        clock.Advance(TimeSpan.FromMinutes(2));
        _tick.Tick();

        rider.MountVnum.Should().Be(0u);
        rider.Player.HorseStamina.Should().Be(0);
        rider.GetOnHorse().Should().Be(Texts.Horse.Tired);
    }

    [Fact]
    public void InTheSaddle_TheTradeAndTheStorageAreRefused_AMatchOrADuelAreNotWhatTheHorseAsks()
    {
        var rider = Rider(5);
        rider.WhyNot(Activity.Trade).Should().BeNull();
        rider.GetOnHorse();
        rider.WhyNot(Activity.Trade)!.Value.Reason.Should().Be(Reason.Mounted);
        rider.WhyNot(Activity.Storage)!.Value.Reason.Should().Be(Reason.Mounted);
        rider.WhyNot(Activity.Sort).Should().BeNull("the bag is his own");
        rider.WhyNot(Activity.Arena).Should().BeNull("the arena puts him off the horse: it does not refuse him");
    }

    [Fact]
    public void InTheSaddle_APrivateShopIsNotOpened()
    {
        var rider = Rider(5);
        rider.GetOnHorse();
        Conn(rider).Packets!.Clear();

        Pallasite.Game.Shops.PrivateShop.TryOpen(rider, new MyShopBuild(), new Pallasite.Game.PrivateShopOptions()).Should().BeNull();

        Said(rider, Texts.PrivateShops.CannotOpen).Should().BeTrue();
    }

    [Fact]
    public void InTheSaddle_AnotherPlayerCannotBeAskedToTrade()
    {
        var rider = Rider(5);
        rider.GetOnHorse();
        Conn(rider).Packets!.Clear();

        Pallasite.Game.PlayerUtils.Trade.Start(rider, Rider(5, 701));

        rider.Trade.Should().BeNull();
        Said(rider, Texts.Trade.CannotTradeNow).Should().BeTrue();
    }

    [Fact]
    public void InTheSaddle_TheShopOfAnNpcIsNotOpened()
    {
        var rider = Rider(5);
        rider.GetOnHorse();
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
        rider.GetOnHorse();
        Conn(rider).Packets!.Clear();

        rider.SashWindow.Open(rider, NSubstitute.Substitute.For<IEntity>(), false);

        rider.SashWindow.IsOpen.Should().BeFalse();
        Said(rider, Texts.Horse.NotInTheSaddle).Should().BeTrue();
    }

    [Fact]
    public void InTheSaddle_TheBlacksmithIsNotAsked()
    {
        var rider = Rider(5);
        rider.GetOnHorse();
        Conn(rider).Packets!.Clear();

        rider.Refinement.OpenAtNpc(rider, NSubstitute.Substitute.For<IEntity>(), new ItemInstance { ItemId = 1, Count = 1 });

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
        rider.GetOnHorse();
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
        rider.GetOnHorse().Should().BeNull();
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
}
