using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Yang picked up by a member of a party is split among the members near him (docs/design/social/party-yang.md)</summary>
public sealed class PartyYangTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task ThreeMembers_OneFarAway_TheTwoNearReadTheirPartsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (picker, _) = await server.EnterGameAsync("yanga", "YangA", ct);
        await using var _a = picker;
        var (near, _) = await server.EnterGameAsync("yangb", "YangB", ct);
        await using var _b = near;
        var (far, _) = await server.EnterGameAsync("yangc", "YangC", ct);
        await using var _c = far;
        var (a, b, c) = ((PlayerEntity)server.Player("YangA"), (PlayerEntity)server.Player("YangB"), (PlayerEntity)server.Player("YangC"));
        await JoinAsync(picker, a, near, b, ct);
        await JoinAsync(picker, a, far, c, ct);
        uint[] had = [];
        await server.OnTheTickAsync(() =>
        {
            b.TookPart();
            c.TookPart();
            c.PositionX = a.PositionX + 20000;
            had = [.. new[] { a, b, c }.Select(p => p.GetPoint(EPoint.GOLD))];
            a.Map!.AddGroundItem(new ItemInstance { ItemId = 1 }, a.PositionX, a.PositionY, 1001);
        });
        var pile = await picker.WaitForAsync<GroundItemAdd>(g => g.ItemId == 1, Timeout, ct);

        await picker.SendAsync(new ItemPickup { Vid = pile.Vid }, ct);

        await picker.WaitForAsync<CharacterPointChange>(p => p.Vid == a.Vid && p.Type == (byte)EPoint.GOLD && p.Amount == 501 && p.Value == (int)had[0] + 501, Timeout, ct);
        await near.WaitForAsync<CharacterPointChange>(p => p.Vid == b.Vid && p.Type == (byte)EPoint.GOLD && p.Amount == 500 && p.Value == (int)had[1] + 500, Timeout, ct);
        await picker.WaitForAsync<GroundItemRemove>(g => g.Vid == pile.Vid, Timeout, ct);
        await far.SyncAsync(ct);
        far.PacketLog.Should().NotContain(e => e.Packet is CharacterPointChange && ((CharacterPointChange)e.Packet).Type == (byte)EPoint.GOLD);
        (await server.ReadAsync(() => c.GetPoint(EPoint.GOLD))).Should().Be(had[2]);
    }

    private static async Task JoinAsync(HeadlessClient leader, PlayerEntity lead, HeadlessClient guest, PlayerEntity joins, CancellationToken ct)
    {
        await leader.SendAsync(new PartyInviteRequest { Vid = joins.Vid }, ct);
        await guest.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guest.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await leader.WaitForAsync<PartyLink>(p => p.Pid == joins.Player.Id, Timeout, ct);
    }
}
