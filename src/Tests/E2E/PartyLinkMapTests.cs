using AwesomeAssertions;
using Pallasite.API.Packets.Party;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>What a party member's window knows of the others when one changes map and comes back (PartyLink: the pid and the vid, 0 where the member has no figure here)</summary>
public sealed class PartyLinkMapTests
{
    private const string Other = "metin2_map_other";
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task AMemberWhoChangesMapAndComesBack_IsLinkedAgainWithTheRightVid_AndCountsOnePacketPerMemberPerWarpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { MoreMaps = [$"{Other} 0 0 4 4"] };
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("plink1", "PLink1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("plink2", "PLink2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("PLink1"), (PlayerEntity)server.Player("PLink2"));
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id && p.Vid == pb.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => pa.Skills.SetLevel(Pallasite.API.Game.Types.Skills.ESkill.LEADERSHIP, (Pallasite.API.Game.Types.Skills.ESkillLevel)20));

        // away: B is on another map, the leader's window gets no figure for him. A new party links the leader to him twice (once as each of
        // the two is put in), so both are waited for before the count: after the first alone, the count was one short
        await a.SyncAsync(ct);
        var links = a.PacketLog.Count(x => x.Packet is PartyLink);
        await server.OnTheTickAsync(() => pb.Teleport(50_000, 60_000));
        await server.FollowWarpAsync("plink2", b, "PLink2", ct);
        pb = (PlayerEntity)server.Player("PLink2");
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id && p.Vid == 0, Timeout, ct);

        // back: the leader's window gets his new vid, and his own gets the leader's
        await server.OnTheTickAsync(() => pb.Teleport(TestServer.StartX, TestServer.StartY));
        await server.FollowWarpAsync("plink2", b, "PLink2", ct);
        pb = (PlayerEntity)server.Player("PLink2");
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id && p.Vid == pb.Vid && p.Vid != 0, Timeout, ct);
        await b.WaitForAsync<PartyLink>(p => p.Pid == pa.Player.Id && p.Vid == pa.Vid, Timeout, ct);
        await a.SyncAsync(ct);

        // two warps (out, back): the leader's window gets one PartyLink each for him, not more
        a.PacketLog.Count(x => x.Packet is PartyLink).Should().Be(links + 2, "one PartyLink per warp of the member for the one other member");

        // out of view of the leader (the view is a few thousand units), the call names him by that vid and reaches him
        await server.OnTheTickAsync(() => pb.PositionX = pa.PositionX + 30_000);
        await a.SendAsync(new PartyUseSkill { SkillIndex = 2, TargetVid = pb.Vid }, ct);
        (await b.WaitForAsync<Pallasite.API.Packets.Quest.QuestScript>(_ => true, Timeout, ct)).Source.Should().Contain("PLink1");
    }
}
