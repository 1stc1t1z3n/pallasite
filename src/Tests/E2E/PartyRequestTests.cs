using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Core.Event;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>"Ask to join the party": <c>/party_request</c> and the leader's answer</summary>
public sealed class PartyRequestTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task AskingAMember_PutsTheQuestionToTheLeader_AndAYesMakesHimAMemberAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, pl) = await EnterAsync("Chefia", ct);
        await using var _ = leader;
        var (member, pm) = await EnterAsync("Vogal", ct);
        await using var __ = member;
        var (asker, pa) = await EnterAsync("Candidato", ct);
        await using var ___ = asker;
        await PartyAsync(leader, pl, member, pm, ct);

        await asker.ChatAsync($"/party_request {pm.Vid}", ct);
        await leader.WaitForAsync<ChatOutcoming>(m => m.Message == $"PartyRequest {pa.Vid}", Timeout, ct);
        await asker.ChatAsync($"/party_request {pl.Vid}", ct); // one question at a time
        await SaidAsync(asker, Texts.Party.RequestPending, ct);
        await member.ChatAsync($"/party_request_accept {pa.Vid}", ct); // not his to answer
        await member.SyncAsync(ct);
        await server.OnTheTickAsync(() => pa.Party.Should().BeNull());

        await leader.ChatAsync($"/party_request_accept {pa.Vid}", ct);
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => ReferenceEquals(pa.Party, pl.Party) && pa.Party is not null), "he is in", ct);
    }

    [Fact]
    public async Task ANo_OrNoAnswer_IsTold_AndCannotBeRepeatedAtOnce_AndALateYesDoesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, pl) = await EnterAsync("Negador", ct);
        await using var _ = leader;
        var (member, pm) = await EnterAsync("Colega", ct);
        await using var __ = member;
        var (asker, pa) = await EnterAsync("Teimoso", ct);
        await using var ___ = asker;
        var (silent, ps) = await EnterAsync("Paciente", ct);
        await using var ____ = silent;
        await PartyAsync(leader, pl, member, pm, ct);

        await asker.ChatAsync($"/party_request {pl.Vid}", ct);
        await leader.WaitForAsync<ChatOutcoming>(m => m.Message == $"PartyRequest {pa.Vid}", Timeout, ct);
        await leader.ChatAsync($"/party_request_deny {pa.Vid}", ct);
        await SaidAsync(asker, Texts.Party.RequestDenied, ct, "Negador");
        await asker.ChatAsync($"/party_request {pl.Vid}", ct);
        await SaidAsync(asker, Texts.Party.RequestWait, ct, "Negador");

        await silent.ChatAsync($"/party_request {pl.Vid}", ct);
        await leader.WaitForAsync<ChatOutcoming>(m => m.Message == $"PartyRequest {ps.Vid}", Timeout, ct);
        await PassAsync(PartyRequests.AnswerWait);
        await SaidAsync(silent, Texts.Party.RequestNoAnswer, ct, "Negador");
        await leader.ChatAsync($"/party_request_accept {ps.Vid}", ct);
        await leader.SyncAsync(ct);
        await server.OnTheTickAsync(() => (pa.Party, ps.Party).Should().Be((null, null)));

        // what is remembered of a no goes away with the wait
        var requests = server.Services.GetRequiredService<PartyRequests>();
        (await server.ReadAsync(() => requests.Refusals)).Should().BeGreaterThanOrEqualTo(2, "the no and the no answer, beside what other tests left");
        await PassAsync(PartyRequests.AskAgainWait);
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => requests.Refusals == 0), "all forgotten", ct);
    }

    [Fact]
    public async Task TheBox_AndTheLevels_AreRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, pl) = await EnterAsync("Fechado", ct);
        await using var _ = leader;
        var (member, pm) = await EnterAsync("Socio", ct);
        await using var __ = member;
        var (asker, pa) = await EnterAsync("Curioso", ct);
        await using var ___ = asker;
        await PartyAsync(leader, pl, member, pm, ct);

        await leader.ChatAsync("/setblockmode 32", ct);
        await leader.WaitForAsync<ChatOutcoming>(m => m.Message == "setblockmode 32", Timeout, ct);
        await asker.ChatAsync($"/party_request {pl.Vid}", ct);
        await SaidAsync(asker, Texts.Party.RequestDenied, ct, "Fechado");
        await leader.ChatAsync("/setblockmode 0", ct);
        await leader.WaitForAsync<ChatOutcoming>(m => m.Message == "setblockmode 0", Timeout, ct);

        await server.OnTheTickAsync(() => pa.Player.Level = 60);
        await asker.ChatAsync($"/party_request {pl.Vid}", ct);
        await SaidAsync(asker, Texts.Party.RequestLevelGap, ct);
        leader.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Should().NotContain(m => m.Message.StartsWith("PartyRequest "));
    }

    [Fact]
    public async Task ARequestSentBeforeHeBeganToWatch_IsNotAccepted_AndAWatcherIsAskedNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, pl) = await EnterAsync("Atento", ct);
        await using var _ = leader;
        var (member, pm) = await EnterAsync("Braco", ct);
        await using var __ = member;
        var (asker, pa) = await EnterAsync("Espreita", ct);
        await using var ___ = asker;
        await PartyAsync(leader, pl, member, pm, ct);
        await asker.ChatAsync($"/party_request {pl.Vid}", ct);
        await leader.WaitForAsync<ChatOutcoming>(m => m.Message == $"PartyRequest {pa.Vid}", Timeout, ct);

        await server.OnTheTickAsync(() => Watch(pa));
        await leader.ChatAsync($"/party_request_accept {pa.Vid}", ct);
        await leader.SyncAsync(ct);
        await server.OnTheTickAsync(() => pa.Party.Should().BeNull());

        // the leader watches: his party is over and no question reaches him
        var (staff, ps) = await EnterAsync("Olheiro", ct);
        await using var ____ = staff;
        await server.OnTheTickAsync(() =>
        {
            ps.Groups.Add(PermGroup.OperatorGroup); // of his rank, so that the click is on somebody he sees
            Watch(pl);
        });
        var before = leader.PacketLog.Count;
        await staff.ChatAsync($"/party_request {pl.Vid}", ct);
        await SaidAsync(staff, Texts.Party.RequestNoParty, ct, "Atento");
        leader.PacketLog.Skip(before).Select(e => e.Packet).OfType<ChatOutcoming>().Should().NotContain(m => m.Message.StartsWith("PartyRequest "));
    }

    [Fact]
    public async Task WhoLeavesTheGameWithARequestOpen_MayAskAgainWhenHeIsBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, pl) = await EnterAsync("Porteiro", ct);
        await using var _ = leader;
        var (member, pm) = await EnterAsync("Guarda", ct);
        await using var __ = member;
        await PartyAsync(leader, pl, member, pm, ct);
        var (asker, pa) = await EnterAsync("Saiu", ct);
        await using (asker)
        {
            await asker.ChatAsync($"/party_request {pl.Vid}", ct);
            await leader.WaitForAsync<ChatOutcoming>(m => m.Message == $"PartyRequest {pa.Vid}", Timeout, ct);
        }

        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Saiu") is null), "he left", ct);
        var (again, back) = await EnterAsync("Saiu", ct);
        await using var ___ = again;

        await again.ChatAsync($"/party_request {pl.Vid}", ct);

        await leader.WaitForAsync<ChatOutcoming>(m => m.Message == $"PartyRequest {back.Vid}", Timeout, ct);
    }

    [Fact]
    public async Task AVidOfAnotherMapNamesNobody_AndALeaderOnAnotherMapStillAnswersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const string other = "metin2_map_b1";
        await using var apart = new TestServer { MoreMaps = [$"{other} 0 0 4 4"], GameSettings = o => o.Portals.WarpSeconds = 0 };
        await apart.InitializeAsync();
        var (leader, _) = await apart.EnterGameAsync("longea", "Longe", ct);
        var (member, _) = await apart.EnterGameAsync("pertoa", "Perto", ct);
        await using var __ = member;
        var (asker, _) = await apart.EnterGameAsync("pedea", "Pede", ct);
        await using var ___ = asker;
        var (pl, pm, pa) = ((PlayerEntity)apart.Player("Longe"), (PlayerEntity)apart.Player("Perto"), (PlayerEntity)apart.Player("Pede"));
        await PartyAsync(leader, pl, member, pm, ct);
        await apart.OnTheTickAsync(() => pl.TryTravel(50_000, 50_000).Should().BeTrue());
        await apart.FollowWarpAsync("longea", leader, "Longe", ct);
        await using var away = leader;
        pl = (PlayerEntity)apart.Player("Longe");

        await asker.ChatAsync($"/party_request {pl.Vid}", ct);
        await SaidAsync(asker, Texts.Party.NotFound, ct);
        await asker.ChatAsync($"/party_request {pm.Vid}", ct);
        await away.WaitForAsync<ChatOutcoming>(m => m.Message == $"PartyRequest {pa.Vid}", Timeout, ct);
        await away.ChatAsync($"/party_request_accept {pa.Vid}", ct);

        await TestServer.WaitUntilAsync(() => apart.ReadAsync(() => ReferenceEquals(pa.Party, pl.Party) && pa.Party is not null), "he is in", ct);
    }

    [Fact]
    public async Task AHiddenLeaderIsNotAvailable_AndNoLineNamesHim_AndWhoIsInADungeonCannotAskAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, pl) = await EnterAsync("Sumido", ct);
        await using var _ = leader;
        var (member, pm) = await EnterAsync("Visivel", ct);
        await using var __ = member;
        var (asker, pa) = await EnterAsync("Buscador", ct);
        await using var ___ = asker;
        await PartyAsync(leader, pl, member, pm, ct);

        await server.OnTheTickAsync(() => pa.CopyPlace = new Pallasite.Game.World.Place(pa.Player.Id, (Pallasite.Game.World.Map)pa.Map!, default, default));
        await asker.ChatAsync($"/party_request {pm.Vid}", ct);
        await SaidAsync(asker, Texts.Party.RequestNotHere, ct);
        await server.OnTheTickAsync(() => pa.CopyPlace = null);

        await asker.ChatAsync($"/party_request {pm.Vid}", ct);
        await leader.WaitForAsync<ChatOutcoming>(m => m.Message == $"PartyRequest {pa.Vid}", Timeout, ct);
        await asker.SyncAsync(ct); // his "you asked", with the name, is read before the mark
        var mark = asker.PacketLog.Count;
        await server.OnTheTickAsync(() => pl.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true));
        await leader.ChatAsync($"/party_request_accept {pa.Vid}", ct); // hidden since he was asked
        await SaidAsync(asker, Texts.Party.RequestLeaderAway, ct);
        await asker.ChatAsync($"/party_request {pm.Vid}", ct);
        await asker.SyncAsync(ct);

        await server.OnTheTickAsync(() => pa.Party.Should().BeNull());
        var told = asker.PacketLog.Skip(mark).Where(e => !e.Sent).Select(e => e.Packet).OfType<ChatOutcoming>().Select(m => m.Message).ToList();
        told.Count(m => m == Pt(Texts.Party.RequestLeaderAway)).Should().Be(2);
        told.Should().NotContain(m => m.Contains("Sumido"));
    }

    /// <summary>A party belongs to who leads it: when he leaves, it ends, and the member who starts the next one leads that. The old leader is in it, hidden, with the question still open</summary>
    [Fact]
    public async Task WhenAHiddenLeadersPartyChangesHands_HisYesDoesNothing_AndTheNewLeaderIsAskedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (old, po) = await EnterAsync("Antigo", ct);
        await using var _ = old;
        var (heir, ph) = await EnterAsync("Herdeiro", ct);
        await using var __ = heir;
        var (asker, pa) = await EnterAsync("Pretendente", ct);
        await using var ___ = asker;
        await PartyAsync(old, po, heir, ph, ct);
        await asker.ChatAsync($"/party_request {po.Vid}", ct);
        await old.WaitForAsync<ChatOutcoming>(m => m.Message == $"PartyRequest {pa.Vid}", Timeout, ct);
        await asker.SyncAsync(ct); // his "you asked", with the name, is read before the mark
        var mark = asker.PacketLog.Count;

        await old.SendAsync(new PartyLeave { Pid = 0 }, ct);
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => po.Party is null && ph.Party is null), "the party is over", ct);
        await PartyAsync(heir, ph, old, po, ct);
        await server.OnTheTickAsync(() => po.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true));
        await old.ChatAsync($"/party_request_accept {pa.Vid}", ct);
        await SaidAsync(asker, Texts.Party.RequestLeaderAway, ct);
        await server.OnTheTickAsync(() =>
        {
            pa.Party.Should().BeNull();
            ph.Party!.Members.Should().HaveCount(2);
        });

        await asker.ChatAsync($"/party_request {ph.Vid}", ct);
        await heir.WaitForAsync<ChatOutcoming>(m => m.Message == $"PartyRequest {pa.Vid}", Timeout, ct);
        await heir.ChatAsync($"/party_request_accept {pa.Vid}", ct);
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => pa.Party is not null && ReferenceEquals(pa.Party, ph.Party)), "he is in the new one", ct);
        await asker.SyncAsync(ct);
        asker.PacketLog.Skip(mark).Where(e => !e.Sent).Select(e => e.Packet).OfType<ChatOutcoming>().Should().NotContain(m => m.Message.Contains("Antigo"));
    }

    /// <summary>The server's timed events as if this long had gone by (the test's clock: no real wait)</summary>
    private Task PassAsync(TimeSpan time)
    {
        var clock = server.Services.GetRequiredService<ServerClock>();
        return server.OnTheTickAsync(() => server.Services.GetRequiredService<EventSystem>().Update(new TickContext(clock, time, clock.Now)));
    }

    // the client offers "ask to join" only on somebody it knows to be in a party
    [Fact]
    public async Task ThoseNear_KnowWhoIsInAParty_AndAreToldOnceAtEachChangeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (seer, _) = await EnterAsync("Vizinho", ct);
        await using var _s = seer;
        var (leader, pl) = await EnterAsync("Puxador", ct);
        await using var _ = leader;
        var (member, pm) = await EnterAsync("Puxado", ct);
        await using var __ = member;
        var mark = seer.PacketLog.Count;

        await PartyAsync(leader, pl, member, pm, ct);
        await seer.SyncAsync(ct);
        Told(seer, mark, pl.Vid).Should().Equal(true);
        Told(seer, mark, pm.Vid).Should().Equal(true);

        var (late, _) = await EnterAsync("Atrasado", ct);
        await using var ___ = late;
        (await late.WaitForAsync<SpawnCharacter>(s => s.Vid == pl.Vid, Timeout, ct)).State.Should().HaveFlag(ESpawnStateFlags.IN_GROUP);

        mark = seer.PacketLog.Count;
        await member.SendAsync(new PartyLeave { Pid = 0 }, ct); // two members: the party ends, the leader is alone
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => pl.Party is null && pm.Party is null), "the party is over", ct);
        await seer.SyncAsync(ct);
        Told(seer, mark, pl.Vid).Should().Equal(false);
        Told(seer, mark, pm.Vid).Should().Equal(false);
    }

    /// <summary>The party bit of each update about <paramref name="vid"/> since <paramref name="mark"/></summary>
    private static IEnumerable<bool> Told(HeadlessClient bot, int mark, uint vid) => bot.PacketLog.Skip(mark).Select(e => e.Packet)
        .OfType<CharacterUpdate>().Where(u => u.Vid == vid).Select(u => u.State.HasFlag(ESpawnStateFlags.IN_GROUP));

    private static void Watch(PlayerEntity player)
    {
        player.Groups.Add(PermGroup.OperatorGroup);
        player.ToggleWatching().Should().NotBeNull();
    }

    private async Task<(HeadlessClient Bot, PlayerEntity Player)> EnterAsync(string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync("p" + name.ToLowerInvariant(), name, ct);
        return (bot, (PlayerEntity)server.Player(name));
    }

    private static async Task PartyAsync(HeadlessClient leader, PlayerEntity pl, HeadlessClient member, PlayerEntity pm, CancellationToken ct)
    {
        await leader.SendAsync(new PartyInviteRequest { Vid = pm.Vid }, ct);
        await member.WaitForAsync<PartyInvite>(p => p.LeaderVid == pl.Vid, Timeout, ct);
        await member.SendAsync(new PartyInviteAnswer { LeaderVid = pl.Vid, Accept = 1 }, ct);
        await member.WaitForAsync<PartyAdd>(p => p.Pid == pl.Player.Id, Timeout, ct);
    }

    private static string Pt(Text text, params object[] args) => text.Format(Language.Pt, args);

    private static Task<ChatOutcoming> SaidAsync(HeadlessClient bot, Text text, CancellationToken ct, params object[] args) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(text, args), Timeout, ct);
}
