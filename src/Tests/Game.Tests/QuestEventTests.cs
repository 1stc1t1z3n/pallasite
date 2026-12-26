using System.Reflection;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Quest;

namespace Game.Tests;

/// <summary>
/// Quest NPC events belong to the player's quest instance: loading a player must not write the process-wide
/// <see cref="GameEventManager"/> (loads run concurrently on the connection threads) nor keep the player alive.
/// </summary>
public class QuestEventTests
{
    private const uint ClickNpc = 20354; // TestQuest
    private const uint GiveNpc = 20016; // TestQuest

    private static QuestManager Quests()
    {
        var services = new ServiceCollection().AddSingleton(Substitute.For<IItemManager>()).BuildServiceProvider();
        var quests = new QuestManager(services, NullLogger<QuestManager>.Instance);
        quests.RegisterQuest(typeof(TestQuest));
        return quests;
    }

    private static IPlayerEntity Player(uint vid)
    {
        var player = Substitute.For<IPlayerEntity>();
        player.Vid.Returns(vid);
        player.Quests.Returns(new Dictionary<string, IQuest>());
        player.CurrentQuest = null; // not a substitute IQuest: no dialog waits yet
        return player;
    }

    private readonly GameEventManager _events = new();

    private int SharedEvents() => _events.CountNpcEvents(ClickNpc) + _events.CountNpcEvents(GiveNpc);

    [Fact]
    public void ConcurrentLoads_DoNotThrowNorWriteSharedEvents()
    {
        var quests = Quests();
        var before = SharedEvents();
        var players = Enumerable.Range(1, 500).Select(i => Player((uint)i)).ToArray();

        Parallel.ForEach(players, quests.InitializePlayer);

        players.Should().AllSatisfy(p => p.Quests.Should().ContainKey(typeof(TestQuest).FullName!));
        SharedEvents().Should().Be(before);
    }

    [Fact]
    public void LoginsAndLogouts_LeaveNoHandlerAndNoReferenceToThePlayer()
    {
        var quests = Quests();
        var before = SharedEvents();

        var first = LoginAndLogout(quests);
        for (var i = 0; i < 100; i++)
        {
            LoginAndLogout(quests);
        }

        SharedEvents().Should().Be(before);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        first.IsAlive.Should().BeFalse("nothing may keep a logged out player alive");
    }

    // Not an NSubstitute substitute: NSubstitute keeps the substitutes it last saw in its per-thread call state,
    // so whether one is still reachable depends on threads and JIT (always alive in Release), not on our code.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoginAndLogout(QuestManager quests)
    {
        var player = DispatchProxy.Create<IPlayerEntity, FakePlayer>();
        quests.InitializePlayer(player);
        Assert.True(player.Quests.ContainsKey(typeof(TestQuest).FullName!)); // not AwesomeAssertions: no extra holder
        return new WeakReference(player);
    }

    /// <summary>Player with only <see cref="IPlayerEntity.Quests"/>; every other member returns its default.</summary>
    public class FakePlayer : DispatchProxy
    {
        private readonly Dictionary<string, IQuest> _quests = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == "get_Quests" ? _quests
            : targetMethod is { ReturnType.IsValueType: true } && targetMethod.ReturnType != typeof(void)
                ? Activator.CreateInstance(targetMethod.ReturnType)
                : null;
    }

    [Fact]
    public void NpcClick_RunsOnlyTheClickingPlayersQuest()
    {
        var quests = Quests();
        var a = Player(1);
        var b = Player(2);
        quests.InitializePlayer(a);
        quests.InitializePlayer(b);

        // TestQuest then waits for the player's answer, so the task stays pending
        _ = _events.OnNpcClickAsync(ClickNpc, a, 99);

        a.Connection.Received().Send(Arg.Any<QuestScript>());
        b.Connection.DidNotReceive().Send(Arg.Any<QuestScript>());
        a.CurrentQuest.Should().BeSameAs(a.Quests[typeof(TestQuest).FullName!]);
    }

    [Fact]
    public void Answer_OptionNotOffered_IsIgnoredOnAChoice_AndEndsTheTalkWhereANextWaits()
    {
        var quests = Quests();
        var player = Player(1);
        quests.InitializePlayer(player);

        // where a [NEXT] page waits, an option answer is the client closing its window (Esc sends the refusal): the talk ends
        var closed = _events.OnNpcClickAsync(ClickNpc, player, 99);
        var quest = player.CurrentQuest!;
        quest.Answer(2).Should().BeTrue("nothing is left to answer");
        closed.IsCanceled.Should().BeTrue();
        player.CurrentQuest.Should().BeNull("the player is not locked");

        // where a choice waits, an option that is not offered is ignored and the choice stays
        var dialog = _events.OnNpcClickAsync(ClickNpc, player, 99); // a [NEXT] page, then 2 options
        quest = player.CurrentQuest!;
        quest.Answer(254).Should().BeTrue();
        quest.Answer(2).Should().BeFalse("only options 0 and 1 were offered");
        quest.Answer(250).Should().BeFalse();
        dialog.IsCompleted.Should().BeFalse();
        player.CurrentQuest.Should().BeSameAs(quest);

        quest.Answer(1).Should().BeTrue();
        dialog.IsCompletedSuccessfully.Should().BeTrue();
        player.CurrentQuest.Should().BeNull("no dialog waits anymore");
        // a second answer (double click, or forged) must not throw on the completed choice
        quest.Answer(0).Should().BeFalse();
    }

    // a second NPC click while a talk with a person waits ends the old talk and begins the new one, once; the old one gets no answer and pays nothing
    [Fact]
    public void NpcClick_WhileATalkWaits_EndsTheOldTalkAndBeginsTheNewOne()
    {
        var quests = Quests();
        var player = Player(1);
        quests.InitializePlayer(player);
        var first = _events.OnNpcClickAsync(ClickNpc, player, 99); // waits on the [NEXT] page
        var quest = player.CurrentQuest!;

        var second = _events.OnNpcClickAsync(ClickNpc, player, 99);

        first.IsCanceled.Should().BeTrue("the old talk ended and went on with nothing");
        second.IsCompleted.Should().BeFalse("the new talk waits on its first page");
        player.Connection.Received(2).Send(Arg.Any<QuestScript>()); // one page of each talk, none twice
        player.CurrentQuest.Should().BeSameAs(quest);
        quest.Answer(254).Should().BeTrue();
        quest.Answer(0).Should().BeTrue();
        second.IsCompletedSuccessfully.Should().BeTrue("the new talk got the answers, once");
        first.IsCompletedSuccessfully.Should().BeFalse();

        // once it ended the player can talk to an NPC again
        _ = _events.OnNpcClickAsync(ClickNpc, player, 99);
        player.CurrentQuest.Should().BeSameAs(quest);
    }

    // a question of the server itself (the dungeon's entry) is not a talk with a person: a click is refused while it is open
    [Fact]
    public void NpcClick_WhileAQuestionOfTheServerIsOpen_IsRefused()
    {
        var quests = Quests();
        var player = Player(1);
        quests.InitializePlayer(player);
        var ask = new InternalQuest(new Pallasite.API.Core.Models.QuestState(), player);
        var question = ask.AskAsync(["Enter?"], "Yes", "No");
        player.CurrentQuest.Should().BeSameAs(ask);
        ask.AskedByServer.Should().BeTrue();

        var click = _events.OnNpcClickAsync(ClickNpc, player, 99);

        click.IsCompletedSuccessfully.Should().BeTrue();
        player.CurrentQuest.Should().BeSameAs(ask, "the question stays");
        question.IsCompleted.Should().BeFalse();
        ask.Answer(0).Should().BeTrue();
        question.IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact]
    public async Task NpcGive_WhileADialogWaits_IsIgnoredAsync()
    {
        var npc = 4_100_000_001u;
        var given = 0;
        _events.RegisterNpcGiveEvent("give", npc, (_, _, _) => { given++; return Task.CompletedTask; });
        var quests = Quests();
        var player = Player(1);
        quests.InitializePlayer(player);
        _ = _events.OnNpcClickAsync(ClickNpc, player, 99);

        await _events.OnNpcGiveAsync(npc, player, new Pallasite.API.Core.Models.ItemInstance(), 1);

        given.Should().Be(0);
    }

    [Fact]
    public void Cancel_EndsTheWaitingDialog()
    {
        var quests = Quests();
        var player = Player(1);
        quests.InitializePlayer(player);
        var dialog = _events.OnNpcClickAsync(ClickNpc, player, 99);
        var quest = player.CurrentQuest!;
        quest.Answer(254).Should().BeTrue(); // now in the choice

        quest.Cancel();

        dialog.IsCanceled.Should().BeTrue();
        player.CurrentQuest.Should().BeNull();
        quest.Answer(0).Should().BeFalse();
    }

    [Theory]
    [InlineData(251)]
    [InlineData(254)]
    [InlineData(255)]
    public void Answer_Above250_IsContinueLikeTheOriginal(byte answer)
    {
        var quests = Quests();
        var player = Player(1);
        quests.InitializePlayer(player);
        var dialog = _events.OnNpcClickAsync(ClickNpc, player, 99); // a [NEXT] page, then a choice

        // as the original: every answer above 250 is "continue", never an option
        player.CurrentQuest!.Answer(answer).Should().BeTrue();
        dialog.IsCompleted.Should().BeFalse("the choice still waits for an option");
    }

    [Fact]
    public async Task AnAnswerThatComesBackInsideTheSend_FindsTheDialogWaitingAsync()
    {
        var quests = Quests();
        var player = Player(1);
        var answers = new Queue<byte>([254, 1]); // Next, then the second option, each given from inside the send of the page
        var pages = new List<string>();
        player.Connection.When(c => c.Send(Arg.Any<QuestScript>())).Do(call =>
        {
            pages.Add(call.Arg<QuestScript>().Source);
            if (answers.TryDequeue(out var answer)) player.CurrentQuest?.Answer(answer);
        });
        quests.InitializePlayer(player);

        var dialog = _events.OnNpcClickAsync(ClickNpc, player, 99);
        var finished = await Task.WhenAny(dialog, Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));

        finished.Should().BeSameAs(dialog, "an answer that is not lost lets the dialog go on");
        pages.Last().Should().Contain("You've chosen: 1");
        player.CurrentQuest.Should().BeNull();
    }

    [Fact]
    public async Task ASendThatThrows_LeavesNoDialogWaitingAsync()
    {
        var quests = Quests();
        var player = Player(1);
        player.Connection.When(c => c.Send(Arg.Any<QuestScript>())).Do(_ => throw new InvalidOperationException("the connection is closed"));
        quests.InitializePlayer(player);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _events.OnNpcClickAsync(ClickNpc, player, 99));
        player.CurrentQuest.Should().BeNull("nothing waits for an answer that cannot come");
    }

    [Theory]
    [InlineData(Language.Pt, "Em que te posso ajudar?")]
    [InlineData(Language.En, "How can I help you?")]
    public void TheMenuOfAnNpcWithSeveralEvents_HasALineAboveItsButtons(Language language, string line)
    {
        var player = Player(1);
        player.Connection.Locale.Returns(language == Language.Pt ? "pt" : "en");
        var pages = new List<string>();
        player.Connection.When(c => c.Send(Arg.Any<QuestScript>())).Do(call => pages.Add(call.Arg<QuestScript>().Source));
        var menu = new InternalQuest(new Pallasite.API.Core.Models.QuestState(), player);

        _ = menu.SelectQuestAsync(["First", "Second"]);

        pages.Should().ContainSingle().Which.Should().Contain(line);
    }

    [Fact]
    public async Task NpcMenu_AnswerOutOfRange_IsIgnoredInsteadOfThrowingAsync()
    {
        // Two events on one NPC: GameEventManager asks which one with InternalQuest, then runs events[selected]
        var npc = 4_100_000_000u;
        var ran = new List<string>();
        _events.RegisterNpcClickEvent("a", npc, (_, _) => { ran.Add("a"); return Task.CompletedTask; });
        _events.RegisterNpcClickEvent("b", npc, (_, _) => { ran.Add("b"); return Task.CompletedTask; });
        var player = Player(1);
        var menu = new InternalQuest(new Pallasite.API.Core.Models.QuestState(), player);
        player.GetQuestInstance<InternalQuest>().Returns(menu);

        var click = _events.OnNpcClickAsync(npc, player, 99);
        menu.Answer(7).Should().BeFalse();
        click.IsFaulted.Should().BeFalse("events[7] does not exist");

        menu.Answer(1).Should().BeTrue();
        await click;
        ran.Should().Equal("b");
    }

    [Fact]
    public void ClickNpcHandler_ReturnsWhileTheDialogWaitsForTheAnswer()
    {
        var quests = Quests();
        var player = Player(1);
        quests.InitializePlayer(player);
        var npc = Substitute.For<IEntity>();
        npc.Vid.Returns(99u);
        npc.EntityClass.Returns(ClickNpc);
        player.Map!.GetEntity(99).Returns(npc);
        var connection = Substitute.For<IGameConnection>();
        connection.Player.Returns(player);

        var handled = new ClickNpcHandler(NullLogger<ClickNpcHandler>.Instance, _events)
            .ExecuteAsync(new GamePacketContext<ClickNpc>(new ClickNpc { Vid = 99 }, connection),
                TestContext.Current.CancellationToken);

        // the connection reads its packets one after the other: the answer only arrives after this returns
        handled.IsCompleted.Should().BeTrue();
        player.CurrentQuest!.Answer(254).Should().BeTrue();
    }
}
