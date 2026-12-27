using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Quest;

namespace Game.Tests;

/// <summary>QM-03: the state of a quest (name and flags), its limits, and how the quest manager loads it</summary>
public class QuestStateTests
{
    [Quest("_duel_block")]
    internal sealed class Owned(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() { }
    }

    [Fact]
    public void AQuestIdWithALeadingUnderscore_IsTheServersOwn_AndCannotBeRegistered()
    {
        var quests = new QuestManager(new ServiceCollection().BuildServiceProvider(), NullLogger<QuestManager>.Instance);

        var register = () => quests.RegisterQuest(typeof(Owned));

        register.Should().Throw<InvalidOperationException>().WithMessage("*server's own rows*");
    }

    [Fact]
    public void NewState_IsEmpty()
    {
        var state = new QuestState("q");

        state.IsEmpty.Should().BeTrue();
        state.Name.Should().BeEmpty();
        state.GetFlag("kills").Should().Be(0);
        state.GetFlag("kills", 7).Should().Be(7);
    }

    [Fact]
    public void FlagAtZero_IsAFlagThatIsNotThere()
    {
        var state = new QuestState("q");
        state.SetFlag("kills", 3);

        state.SetFlag("kills", 0);

        state.HasFlag("kills").Should().BeFalse();
        state.Flags.Should().BeEmpty();
        state.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void AddFlag_CountsAndStopsAtTheLimitsOfAnInt()
    {
        var state = new QuestState("q");

        state.AddFlag("kills", 4).Should().Be(4);
        state.AddFlag("kills", -1).Should().Be(3);
        state.SetFlag("kills", int.MaxValue - 1);
        state.AddFlag("kills", 10).Should().Be(int.MaxValue);
        state.SetFlag("kills", int.MinValue + 1);
        state.AddFlag("kills", -10).Should().Be(int.MinValue);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Kills")]
    [InlineData("kills 5")]
    [InlineData("matanças")]
    [InlineData("a;b")]
    [InlineData("0123456789012345678901234567890123")] // 34
    public void NamesThatAreNotValid_AreRefused(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var state = new QuestState("q");

        state.Invoking(x => x.SetFlag(name, 1)).Should().Throw<ArgumentException>();
        if (name.Length != 0) state.Invoking(x => x.SetName(name)).Should().Throw<ArgumentException>();
        state.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Name_OfThirtyTwoCharacters_Passes()
    {
        var state = new QuestState("q");

        state.SetName(new string('a', QuestState.MaxNameLength));

        state.Name.Should().HaveLength(32);
    }

    [Fact]
    public void FlagsPerQuest_AreLimited_AndFreedByRemovingOne()
    {
        var state = new QuestState("q");
        for (var i = 0; i < QuestState.MaxFlagsPerQuest; i++) state.SetFlag($"f{i}", 1);

        state.Invoking(x => x.SetFlag("one_more", 1)).Should().Throw<QuestLimitException>();
        state.TrySetFlag("one_more", 1).Should().BeFalse();
        state.SetFlag("f0", 9); // changing one that exists is no new flag
        state.SetFlag("f1", 0);
        state.TrySetFlag("one_more", 1).Should().BeTrue();
        state.Flags.Should().HaveCount(QuestState.MaxFlagsPerQuest);
    }

    [Fact]
    public void FlagsPerPlayer_AreLimitedAcrossQuests()
    {
        var budget = new QuestFlagBudget();
        var quests = Enumerable.Range(0, QuestState.MaxFlagsPerPlayer / QuestState.MaxFlagsPerQuest + 1).Select(i => new QuestState($"q{i}", budget)).ToArray();
        var set = 0;
        foreach (var quest in quests)
        {
            for (var i = 0; i < QuestState.MaxFlagsPerQuest && set < QuestState.MaxFlagsPerPlayer; i++, set++)
            {
                quest.SetFlag($"f{i}", 1);
            }
        }

        set.Should().Be(QuestState.MaxFlagsPerPlayer);
        quests[^1].Invoking(x => x.SetFlag("late", 1)).Should().Throw<QuestLimitException>();
        quests[0].SetFlag("f0", 0);
        quests[^1].SetFlag("late", 1);
        budget.Used.Should().Be(QuestState.MaxFlagsPerPlayer);
    }

    [Fact]
    public void Reset_FreesTheFlagsOfTheBudget()
    {
        var budget = new QuestFlagBudget();
        var state = new QuestState("q", budget);
        state.SetName("step2");
        state.SetFlag("a", 1);
        state.SetFlag("b", 2);

        state.Reset();

        state.IsEmpty.Should().BeTrue();
        budget.Used.Should().Be(0);
    }

    [Fact]
    public void Changed_IsRaisedOncePerChange_NeverForNoChange()
    {
        var state = new QuestState("q");
        var raised = 0;
        state.Changed += _ => raised++;

        state.SetName("step1");
        state.SetName("step1");
        state.SetFlag("a", 5);
        state.SetFlag("a", 5);
        state.SetFlag("never", 0);
        state.ClearFlag("never");
        state.AddFlag("a", 0);
        state.Reset();
        state.Reset();

        raised.Should().Be(3);
    }

    [Fact]
    public void TryTransition_OnlyFromTheStateItIsIn()
    {
        var state = new QuestState("q");
        state.SetName("open");

        state.TryTransition("closed", "done").Should().BeFalse();
        state.Name.Should().Be("open");
        state.TryTransition("open", "done").Should().BeTrue();
        state.TryTransition("open", "done").Should().BeFalse("the second answer of the same dialog");
        state.Name.Should().Be("done");
    }

    [Fact]
    public void TryTransition_WithFlags_MovesTheNameAndTheFlagsInOneChange()
    {
        var state = new QuestState("q");
        state.SetFlag("kills", 4);
        var raised = 0;
        state.Changed += _ => raised++;

        state.TryTransition("open", "run", ("kills", 0), ("kind", 7)).Should().BeFalse("the state is not open");
        raised.Should().Be(0);
        state.GetFlag("kind").Should().Be(0);

        state.TryTransition("", "run", ("kills", 0), ("kind", 7)).Should().BeTrue();
        raised.Should().Be(1, "one change, so nobody sees the new name without its flags");
        (state.Name, state.GetFlag("kills"), state.GetFlag("kind")).Should().Be(("run", 0, 7));
    }

    [Fact]
    public void TryTransition_WithFlags_ChangesNothingWhenALimitWouldBePassed()
    {
        var state = new QuestState("q");
        for (var i = 0; i < QuestState.MaxFlagsPerQuest; i++) state.SetFlag($"f{i}", 1);

        var act = () => state.TryTransition("", "run", ("one_more", 1));

        act.Should().Throw<QuestLimitException>();
        state.Name.Should().BeEmpty();
        state.HasFlag("one_more").Should().BeFalse();
    }

    [Fact]
    public void Load_KeepsWhatFits_AndCountsWhatDoesNot()
    {
        var budget = new QuestFlagBudget();
        var state = new QuestState("q", budget);
        var flags = Enumerable.Range(0, QuestState.MaxFlagsPerQuest + 3)
            .Select(i => new KeyValuePair<string, int>($"f{i}", i + 1))
            .Append(new("BAD NAME", 1)).Append(new("zero", 0)).Append(new("f0", 99)); // repeated

        var left = state.Load("step3", flags);

        state.Name.Should().Be("step3");
        state.Flags.Should().HaveCount(QuestState.MaxFlagsPerQuest);
        state.GetFlag("f0").Should().Be(1, "the first of a repeated name stays");
        left.Should().Be(3 + 1 + 1 + 1);
        budget.Used.Should().Be(QuestState.MaxFlagsPerQuest);
    }

    [Fact]
    public void Load_DoesNotRaiseChanged()
    {
        var state = new QuestState("q");
        state.Changed += _ => throw new InvalidOperationException("a load is not a change");

        state.Load("x", [new("a", 1)]);

        state.GetFlag("a").Should().Be(1);
    }

    // --- the manager: ids, aliases, removed and volatile quests ---

    [Quest("alpha")]
    public sealed class Alpha(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init()
        {
        }
    }

    [Quest("beta", Aliases = ["beta_old", "beta_older"])]
    public sealed class Beta(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init()
        {
        }
    }

    [Quest]
    public sealed class Volatile(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init()
        {
        }
    }

    [Quest("Bad Id")]
    public sealed class BadId(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init()
        {
        }
    }

    /// <summary>MySQL would take it for "alpha"</summary>
    [Quest("Alpha")]
    public sealed class AlphaInCapitals(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init()
        {
        }
    }

    [Quest("alpha")]
    public sealed class SameIdAsAlpha(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init()
        {
        }
    }

    [Quest("gamma", Aliases = ["alpha"])]
    public sealed class AliasOfAlpha(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init()
        {
        }
    }

    private static QuestManager Manager(params Type[] types)
    {
        var manager = new QuestManager(new ServiceCollection().BuildServiceProvider(),
            NullLogger<QuestManager>.Instance);
        foreach (var type in types) manager.RegisterQuest(type);
        return manager;
    }

    private static IPlayerEntity Player()
    {
        var player = Substitute.For<IPlayerEntity>();
        player.Quests.Returns(new Dictionary<string, IQuest>());
        return player;
    }

    private static QuestState StateOf(IPlayerEntity player, Type quest) => player.Quests[quest.FullName!].State;

    [Fact]
    public void Initialize_GivesEachQuestTheStateSavedUnderItsId()
    {
        var manager = Manager(typeof(Alpha), typeof(Beta));
        var player = Player();

        manager.InitializePlayer(player, [
            new QuestStateData("alpha", "step2", [new("kills", 5)]),
            new QuestStateData("beta", "", [new("x", 1)]),
        ]);

        StateOf(player, typeof(Alpha)).Name.Should().Be("step2");
        StateOf(player, typeof(Alpha)).GetFlag("kills").Should().Be(5);
        StateOf(player, typeof(Alpha)).QuestId.Should().Be("alpha");
        StateOf(player, typeof(Beta)).GetFlag("x").Should().Be(1);
    }

    [Fact]
    public void Initialize_WithNothingSaved_StartsEveryQuestEmpty()
    {
        var manager = Manager(typeof(Alpha));
        var player = Player();

        manager.InitializePlayer(player);

        StateOf(player, typeof(Alpha)).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Initialize_RenamedQuest_TakesTheStateOfItsOlderId()
    {
        var manager = Manager(typeof(Beta));
        var player = Player();

        manager.InitializePlayer(player, [new QuestStateData("beta_older", "mid", [new("n", 2)])]);

        StateOf(player, typeof(Beta)).Name.Should().Be("mid");
        StateOf(player, typeof(Beta)).GetFlag("n").Should().Be(2);
    }

    [Fact]
    public void Initialize_RenamedQuest_PrefersTheStateUnderTheNewId()
    {
        var manager = Manager(typeof(Beta));
        var player = Player();

        manager.InitializePlayer(player, [
            new QuestStateData("beta_old", "old", []),
            new QuestStateData("beta", "new", []),
        ]);

        StateOf(player, typeof(Beta)).Name.Should().Be("new");
    }

    [Fact]
    public void Initialize_StateOfAQuestThatNoLongerExists_IsIgnored()
    {
        var manager = Manager(typeof(Alpha));
        var player = Player();

        var load = () => manager.InitializePlayer(player, [
            new QuestStateData("removed_quest", "step9", [new("x", 1)]),
            new QuestStateData("alpha", "step1", []),
        ]);

        load.Should().NotThrow();
        player.Quests.Should().ContainSingle();
        StateOf(player, typeof(Alpha)).Name.Should().Be("step1");
    }

    [Fact]
    public void Initialize_QuestWithoutAnId_WorksAndHasNoIdToSaveUnder()
    {
        var manager = Manager(typeof(Volatile));
        var player = Player();

        manager.InitializePlayer(player, [new QuestStateData("", "x", [])]);

        StateOf(player, typeof(Volatile)).QuestId.Should().BeEmpty();
        StateOf(player, typeof(Volatile)).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Initialize_SavedFlagsOverTheLimit_AreCutNotFatal()
    {
        var manager = Manager(typeof(Alpha), typeof(Beta));
        var player = Player();
        var many = Enumerable.Range(0, 200).Select(i => new KeyValuePair<string, int>($"f{i}", 1)).ToArray();

        manager.InitializePlayer(player, [new QuestStateData("alpha", "", many), new QuestStateData("beta", "", many)]);

        StateOf(player, typeof(Alpha)).Flags.Should().HaveCount(QuestState.MaxFlagsPerQuest);
        StateOf(player, typeof(Beta)).Flags.Should().HaveCount(QuestState.MaxFlagsPerQuest);
    }

    [Fact]
    public void Register_BadIdOrAnIdAnotherQuestHas_IsRefused()
    {
        var manager = Manager(typeof(Alpha));
        foreach (var bad in new[] { typeof(BadId), typeof(AlphaInCapitals), typeof(SameIdAsAlpha), typeof(AliasOfAlpha), typeof(Alpha) })
        {
            manager.Invoking(x => x.RegisterQuest(bad)).Should().Throw<InvalidOperationException>()
                .WithMessage($"*{bad.Name}*");
        }

        var player = Player();

        manager.InitializePlayer(player);

        player.Quests.Keys.Should().BeEquivalentTo([typeof(Alpha).FullName]);
    }
}
