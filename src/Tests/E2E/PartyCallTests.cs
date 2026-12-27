using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.Game.Extensions;
using Pallasite.API;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CG-19: the leader calls a member to his side (with a question and guards of our own), and the dungeon rules of leaving and removing</summary>
public sealed class PartyCallTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const byte CallSkill = 2;

    private static async Task JoinAsync(HeadlessClient leader, IPlayerEntity lead, HeadlessClient guest, IPlayerEntity guestPlayer, CancellationToken ct)
    {
        await leader.SendAsync(new PartyInviteRequest { Vid = guestPlayer.Vid }, ct);
        await guest.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guest.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await guest.WaitForAsync<PartyAdd>(p => p.Pid == lead.Player.Id, Timeout, ct);
        await leader.WaitForAsync<PartyLink>(p => p.Pid == guestPlayer.Player.Id, Timeout, ct);
    }

    /// <summary>The next question, and not another page: a yes is followed by the page that closes its window, which a wait for any script takes for the next call</summary>
    private static Task<QuestScript> QuestionAsync(HeadlessClient bot, CancellationToken ct) =>
        bot.WaitForAsync<QuestScript>(q => q.Source.Contains("[QUESTION", StringComparison.Ordinal), Timeout, ct);

    private static Task InACopyAsync(TestServer server, IPlayerEntity who) => server.OnTheTickAsync(() =>
    {
        var p = (PlayerEntity)who;
        p.CopyPlace = new Pallasite.Game.World.Place(p.Player.Id, (Pallasite.Game.World.Map)p.Map!, (p.PositionX, p.PositionY), (0, 0));
    });

    [Fact]
    public async Task TheCall_AsksTheMember_MovesHimOnYes_AndWaitsBetweenCallsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("chama1", "Chama1", ct);
        await using var _ = leader;
        var (member, _) = await server.EnterGameAsync("chama2", "Chama2", ct);
        await using var __ = member;
        IPlayerEntity lead = server.Player("Chama1"), mate = server.Player("Chama2");
        await JoinAsync(leader, lead, member, mate, ct);
        var (l, m) = ((PlayerEntity)lead, (PlayerEntity)mate);

        // below Leadership 20 nothing is asked
        await server.OnTheTickAsync(() => lead.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)19));
        await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = mate.Vid }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyCall.NeedsLeadership.Format(Language.Pt, 20), Timeout, ct);

        // at 20 the member is asked, and a "no" tells the leader
        await server.OnTheTickAsync(() =>
        {
            lead.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)20);
            m.PositionX = l.PositionX + 3_000;
            m.PositionY = l.PositionY;
        });
        await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = mate.Vid }, ct);
        var question = await QuestionAsync(member, ct);
        question.Source.Should().Contain("Chama1");
        var options = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Party;
        options.CallRetrySeconds = 0; // the longer wait after a "no" has its own setting; this test is about the wait between calls
        await member.AnswerQuestAsync(2, ct); // the last option, which the client also sends for Esc: a plain "no"
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyCall.Refused.Format(Language.Pt, "Chama2"), Timeout, ct);
        Math.Abs(m.PositionX - l.PositionX).Should().BeGreaterThan(2_000, "he did not go");

        // a second call at once: the leader waits
        await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = mate.Vid }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("<Grupo> Espera", StringComparison.Ordinal), Timeout, ct);

        // the waits are settings: with them at 0 the yes puts him beside the leader
        options.CallWaitSeconds = 0;
        await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = mate.Vid }, ct);
        await QuestionAsync(member, ct);
        await member.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(Math.Abs(m.PositionX - l.PositionX) <= 400 && Math.Abs(m.PositionY - l.PositionY) <= 400), "the member stands beside the leader", ct);
        var armed = true;
        await server.OnTheTickAsync(() => armed = m.CallTimeoutArmed); // on the tick: the move is seen before the answer's own tick has ended
        armed.Should().BeFalse("the timer of a question ends with it, so an old one never closes a later question");
        (options.CallWaitSeconds, options.CallRetrySeconds) = (30, 120);
    }

    [Fact]
    public async Task AYesWhileAShopIsOpen_MovesNobody_AndTheOptionNotToBeAskedAgainIsKeptAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("chamd1", "ChamD1", ct);
        await using var _ = leader;
        var (member, _) = await server.EnterGameAsync("chamd2", "ChamD2", ct);
        await using var __ = member;
        IPlayerEntity lead = server.Player("ChamD1"), mate = server.Player("ChamD2");
        await JoinAsync(leader, lead, member, mate, ct);
        var (l, m) = ((PlayerEntity)lead, (PlayerEntity)mate);
        var options = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Party;
        (options.CallWaitSeconds, options.CallRetrySeconds) = (0, 0);
        await server.OnTheTickAsync(() =>
        {
            lead.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)20);
            m.PositionX = l.PositionX + 3_000;
            m.PositionY = l.PositionY;
        });

        // the member says yes, but a shop opened in between: nobody is moved, the leader is told
        await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = mate.Vid }, ct);
        await QuestionAsync(member, ct);
        await server.OnTheTickAsync(() => m.OwnShop = (Pallasite.Game.Shops.PrivateShop)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Pallasite.Game.Shops.PrivateShop)));
        await member.AnswerQuestAsync(0, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyCall.Busy.Format(Language.Pt, "ChamD2"), Timeout, ct);
        Math.Abs(m.PositionX - l.PositionX).Should().BeGreaterThan(2_000);
        await server.OnTheTickAsync(() => m.OwnShop = null);

        // "stay, and do not ask again": the next call is not even put to him
        await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = mate.Vid }, ct);
        await QuestionAsync(member, ct);
        await member.AnswerQuestAsync(1, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyCall.Refused.Format(Language.Pt, "ChamD2"), Timeout, ct);
        await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = mate.Vid }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyCall.Refused.Format(Language.Pt, "ChamD2"), Timeout, ct);
        m.CallTimeoutArmed.Should().BeFalse();
        (options.CallWaitSeconds, options.CallRetrySeconds) = (30, 120);
    }

    [Fact]
    public async Task TheCall_IsRefused_InADungeon_AndForNonMembers_WithNoQuestionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("chamb1", "ChamB1", ct);
        await using var _ = leader;
        var (member, _) = await server.EnterGameAsync("chamb2", "ChamB2", ct);
        await using var __ = member;
        var (stranger, _) = await server.EnterGameAsync("chamb3", "ChamB3", ct);
        await using var ___ = stranger;
        IPlayerEntity lead = server.Player("ChamB1"), mate = server.Player("ChamB2"), other = server.Player("ChamB3");
        await JoinAsync(leader, lead, member, mate, ct);
        await server.OnTheTickAsync(() => lead.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)20));

        await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = other.Vid }, ct); // not in the party: nothing at all
        await InACopyAsync(server, mate);
        await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = mate.Vid }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyCall.Busy.Format(Language.Pt, "ChamB2"), Timeout, ct);
    }

    [Fact]
    public async Task InsideADungeon_NobodyLeaves_IsRemoved_OrEndsThePartyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("chamc1", "ChamC1", ct);
        await using var _ = leader;
        var (a, _) = await server.EnterGameAsync("chamc2", "ChamC2", ct);
        await using var __ = a;
        var (b, _) = await server.EnterGameAsync("chamc3", "ChamC3", ct);
        await using var ___ = b;
        IPlayerEntity lead = server.Player("ChamC1"), pa = server.Player("ChamC2"), pb = server.Player("ChamC3");
        await JoinAsync(leader, lead, a, pa, ct);
        await JoinAsync(leader, lead, b, pb, ct);
        await InACopyAsync(server, pa);

        await a.SendAsync(new PartyLeave { Pid = 0 }, ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Party.InDungeonLeave.Format(Language.Pt), Timeout, ct);
        await leader.SendAsync(new PartyLeave { Pid = pa.Player.Id }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Party.InDungeonKick.Format(Language.Pt), Timeout, ct);
        await leader.SendAsync(new PartyLeave { Pid = 0 }, ct); // the leader leaving ends the party: a member is inside
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Party.InDungeonDisband.Format(Language.Pt), Timeout, ct);
        lead.Party!.Members.Should().HaveCount(3);

        // a member who is outside, removed while another is inside, is allowed
        await leader.SendAsync(new PartyLeave { Pid = pb.Player.Id }, ct);
        await b.WaitForAsync<PartyRemove>(p => p.Pid == pb.Player.Id, Timeout, ct);
        lead.Party!.Members.Should().HaveCount(2);
    }

    [Fact]
    public async Task AfterANo_TheSameMemberWaits_AnotherCanBeAsked_AndTheFirstCanBeAskedAgainWhenItIsOverAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("chame1", "ChamE1", ct);
        await using var _ = leader;
        var (a, _) = await server.EnterGameAsync("chame2", "ChamE2", ct);
        await using var __ = a;
        var (b, _) = await server.EnterGameAsync("chame3", "ChamE3", ct);
        await using var ___ = b;
        IPlayerEntity lead = server.Player("ChamE1"), pa = server.Player("ChamE2"), pb = server.Player("ChamE3");
        await JoinAsync(leader, lead, a, pa, ct);
        await JoinAsync(leader, lead, b, pb, ct);
        await server.OnTheTickAsync(() => lead.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)20));
        var options = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Party;
        (options.CallWaitSeconds, options.CallRetrySeconds) = (0, 3); // no wait between calls; 3 s before the same member is asked again
        try
        {
            await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = pa.Vid }, ct);
            await QuestionAsync(a, ct);
            await a.AnswerQuestAsync(2, ct);
            await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyCall.Refused.Format(Language.Pt, "ChamE2"), Timeout, ct);

            // the same member: not before the wait is over
            await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = pa.Vid }, ct);
            await leader.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("<Grupo> Espera", StringComparison.Ordinal), Timeout, ct);

            // another member: asked at once
            await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = pb.Vid }, ct);
            await QuestionAsync(b, ct);
            await b.AnswerQuestAsync(2, ct);
            await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyCall.Refused.Format(Language.Pt, "ChamE3"), Timeout, ct);

            // and when it is over the first one is asked again
            await Task.Delay(3_200, ct);
            await leader.SendAsync(new PartyUseSkill { SkillIndex = CallSkill, TargetVid = pa.Vid }, ct);
            await QuestionAsync(a, ct);
            await a.AnswerQuestAsync(2, ct);
        }
        finally
        {
            (options.CallWaitSeconds, options.CallRetrySeconds) = (30, 120);
        }
    }
}
