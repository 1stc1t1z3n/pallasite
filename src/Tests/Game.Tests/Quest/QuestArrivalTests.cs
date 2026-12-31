using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>QM-07: the place a quest waits for, checked in the validated movement, and the arrow packets it sends</summary>
public class QuestArrivalTests
{
    private const int PlaceX = 5000, PlaceY = 6000, Radius = 200;

    internal sealed class Waiter(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public int Arrived { get; private set; }

        public override void Init() => RegisterArrival(7, "none", PlaceX, PlaceY, Radius, () =>
        {
            Arrived++;
            return Task.CompletedTask;
        });

        public bool Open { get; set; } = true;

        public void Show() => ShowArrow(3, new string('N', 40), PlaceX, PlaceY);
        public void Hide() => HideArrow(3);
    }

    /// <summary>Uses the same place number as <see cref="Waiter"/>, for a place of its own</summary>
    internal sealed class Twin(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public void Show() => ShowArrow(3, "Twin", 0, 0);

        public int Arrived { get; private set; }

        public override void Init() => RegisterArrival(7, "none", PlaceX + 5000, PlaceY, Radius, () =>
        {
            Arrived++;
            return Task.CompletedTask;
        });
    }

    private static (TickWorld World, PlayerEntity Player, Waiter Quest) Setup()
    {
        var world = new TickWorld(mobs: 0, players: 1);
        var player = world.Players[0];
        var quests = new QuestManager(new ServiceCollection().BuildServiceProvider(), NullLogger<QuestManager>.Instance);
        quests.RegisterQuest(typeof(Waiter));
        quests.RegisterQuest(typeof(Twin));
        quests.InitializePlayer(player);
        var quest = player.GetQuestInstance<Waiter>()!;
        return (world, player, quest);
    }

    private static string Map(PlayerEntity player) => player.Map!.Name;

    [Fact]
    public void APush_RaisesNothing_ButHisNextStepInsideTheCircleCounts()
    {
        var (world, player, quest) = Setup();
        using var _w = world;
        quest.Areas.Clear();
        quest.Areas.Add(new QuestArea(7, Map(player), PlaceX, PlaceY, Radius, null));

        player.CheckQuestAreas(PlaceX, PlaceY, pushed: true);
        quest.Arrived.Should().Be(0, "a push raises nothing by itself");
        player.CheckQuestAreas(PlaceX + 10, PlaceY);
        quest.Arrived.Should().Be(1, "his next step inside counts");
    }

    [Fact]
    public void APlaceThatIgnoresPushes_NeedsAStepInFromOutside()
    {
        var (world, player, quest) = Setup();
        using var _w = world;
        quest.Areas.Clear();
        quest.Areas.Add(new QuestArea(7, Map(player), PlaceX, PlaceY, Radius, null) { NotByPush = true });

        player.CheckQuestAreas(PlaceX, PlaceY, pushed: true);
        player.CheckQuestAreas(PlaceX + 10, PlaceY);
        quest.Arrived.Should().Be(0, "pushed in, then a step inside: not ridden to");
        player.CheckQuestAreas(PlaceX + 1000, PlaceY);
        player.CheckQuestAreas(PlaceX, PlaceY);
        quest.Arrived.Should().Be(1, "out and in again by his own steps");
    }

    [Fact]
    public void ComingIntoThePlace_FiresOnce_AndAgainOnlyAfterLeavingIt()
    {
        var (world, player, quest) = Setup();
        using var _w = world;
        quest.Areas.Clear();
        quest.Areas.Add(new QuestArea(7, Map(player), PlaceX, PlaceY, Radius, null));

        player.CheckQuestAreas(PlaceX + 1000, PlaceY);
        quest.Arrived.Should().Be(0, "it is far");
        player.CheckQuestAreas(PlaceX + Radius, PlaceY);
        quest.Arrived.Should().Be(1, "the edge of the circle is in");
        player.CheckQuestAreas(PlaceX, PlaceY);
        quest.Arrived.Should().Be(1, "still in: no second time");
        player.CheckQuestAreas(PlaceX + Radius + 1, PlaceY);
        player.CheckQuestAreas(PlaceX, PlaceY + 50);
        quest.Arrived.Should().Be(2, "it left and came back");
    }

    [Fact]
    public void AnAcceptedStep_IsWhatChecksThePlace()
    {
        var (world, player, quest) = Setup();
        using var _w = world;
        quest.Areas.Clear();
        quest.Areas.Add(new QuestArea(7, Map(player), player.PositionX + 50, player.PositionY, Radius, null));

        player.AcceptClientPosition(player.PositionX + 50, player.PositionY).Should().BeTrue("a short step is a valid one");

        quest.Arrived.Should().Be(1);
    }

    [Fact]
    public void TwoQuestsWithTheSameNumber_OnlyTheOwnerOfThePlaceHearsIt()
    {
        var (world, player, quest) = Setup();
        using var _w = world;
        var twin = player.GetQuestInstance<Twin>()!;
        quest.Areas.Clear();
        quest.Areas.Add(new QuestArea(7, Map(player), PlaceX, PlaceY, Radius, null));
        twin.Areas.Clear();
        twin.Areas.Add(new QuestArea(7, Map(player), PlaceX + 5000, PlaceY, Radius, null));

        player.CheckQuestAreas(PlaceX, PlaceY);

        (quest.Arrived, twin.Arrived).Should().Be((1, 0), "the twin's place was never entered");
    }

    [Fact]
    public void APlace_IsAskedForOnlyWhileItsConditionHolds()
    {
        var (world, player, quest) = Setup();
        using var _w = world;
        quest.Areas.Clear();
        quest.Areas.Add(new QuestArea(7, Map(player), PlaceX, PlaceY, Radius, () => quest.Open));

        quest.Open = false;
        player.CheckQuestAreas(PlaceX, PlaceY);
        quest.Arrived.Should().Be(0, "the quest is in another step");

        quest.Open = true;
        player.CheckQuestAreas(PlaceX, PlaceY);
        quest.Arrived.Should().Be(1, "the step came while he stood there: it counts as entered now");
    }

    [Fact]
    public void TwoQuestsWithTheSameSlot_GetNumbersOfTheirOwn()
    {
        var (world, player, quest) = Setup();
        using var _w = world;
        var sent = new List<object>();
        world.Connections[0].Packets = sent;

        quest.Show();
        player.GetQuestInstance<Twin>()!.Show();

        sent.OfType<TargetCreate>().Select(t => t.Id).Should().Equal(10003, 10003 + 16);
    }

    [Fact]
    public void AWarp_ForgetsThatHeWasInside()
    {
        var (world, player, quest) = Setup();
        using var _w = world;
        quest.Areas.Clear();
        quest.Areas.Add(new QuestArea(7, Map(player), PlaceX, PlaceY, Radius, null));
        player.CheckQuestAreas(PlaceX, PlaceY);

        quest.ForgetArrows(); // what the login and the arrival after a warp do
        player.CheckQuestAreas(PlaceX, PlaceY);

        quest.Arrived.Should().Be(2, "he arrived again, on the new map");
    }

    [Fact]
    public void AnotherMapName_NeverCounts()
    {
        var (world, player, quest) = Setup();
        using var _w = world;

        player.CheckQuestAreas(PlaceX, PlaceY); // the area is on the map "none", the player is not there

        quest.Arrived.Should().Be(0);
    }

    [Fact]
    public void TheArrow_IsACreateThenAnUpdate_AndTheNameIsCut()
    {
        var (world, player, quest) = Setup();
        using var _w = world;
        var sent = new List<object>();
        world.Connections[0].Packets = sent;

        quest.Show();
        quest.Show(); // the same number again: deleted first
        quest.Hide();

        sent.Should().HaveCount(6);
        sent[0].Should().BeOfType<TargetCreate>().Which.Should().BeEquivalentTo(new TargetCreate { Id = 10003, Name = new string('N', 32), Type = TargetCreate.Place });
        sent[1].Should().BeOfType<TargetUpdate>().Which.Should().BeEquivalentTo(new TargetUpdate { Id = 10003, X = PlaceX, Y = PlaceY });
        sent[2].Should().BeOfType<TargetDelete>().Which.Id.Should().Be(10003);
        sent[3].Should().BeOfType<TargetCreate>();
        sent[4].Should().BeOfType<TargetUpdate>();
        sent[5].Should().BeOfType<TargetDelete>().Which.Id.Should().Be(10003);
    }
}
