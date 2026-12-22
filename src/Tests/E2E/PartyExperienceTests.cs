using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>BAL-05 (party half): the experience of a kill is shared by the party members near it (docs/design/party-experience.md)</summary>
public sealed class PartyExperienceTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static async Task<(HeadlessClient Killer, HeadlessClient Friend, PlayerEntity KillerPlayer, PlayerEntity FriendPlayer)>
        PartyOfTwoAsync(TestServer server, string name, CancellationToken ct)
    {
        var (killer, _) = await server.EnterGameAsync(name.ToLowerInvariant() + "a", name + "A", ct);
        var (friend, _) = await server.EnterGameAsync(name.ToLowerInvariant() + "b", name + "B", ct);
        var lead = server.Player(name + "A");
        var guest = server.Player(name + "B");
        await killer.SendAsync(new PartyInviteRequest { Vid = guest.Vid }, ct);
        await friend.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await friend.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await killer.WaitForAsync<PartyLink>(p => p.Pid == guest.Player.Id, Timeout, ct);
        return (killer, friend, (PlayerEntity)lead, (PlayerEntity)guest);
    }

    [Fact]
    public async Task ATwoMemberParty_SharesTheKill_EachWithTheBonusPoolHalf()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (killer, friend, lead, guest) = await PartyOfTwoAsync(server, "Divide", ct);
        await using var _ = killer;
        await using var __ = friend;
        var dog = server.SpawnMonster(TestServer.WildDog, lead.PositionX + 100, lead.PositionY);
        await killer.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => guest.TookPart()); // S2-68: who shares has taken part

        await TestServer.KillAsync(killer, lead, dog, ct, 0);

        // 15 XP of the dog, +12 % for two members: a pool of 16, half each (same level): 8 (alone it would be all 15)
        var mine = await killer.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.EXPERIENCE] > 0, Timeout, ct);
        var theirs = await friend.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.EXPERIENCE] > 0, Timeout, ct);
        (mine.Points[(int)EPoint.EXPERIENCE], theirs.Points[(int)EPoint.EXPERIENCE]).Should().Be((8, 8));
    }

    [Fact]
    public async Task AMemberWhoTookNoPart_GetsNothing_AndIsToldOnce_TheKillerKeepsTheWholeKill()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (killer, friend, lead, guest) = await PartyOfTwoAsync(server, "Parado", ct);
        await using var _ = killer;
        await using var __ = friend;
        await server.OnTheTickAsync(() => guest.ForgetTakingPart());
        var dog = server.SpawnMonster(TestServer.WildDog, lead.PositionX + 100, lead.PositionY);
        await killer.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);

        await TestServer.KillAsync(killer, lead, dog, ct, 0);

        var mine = await killer.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.EXPERIENCE] > 0, Timeout, ct);
        mine.Points[(int)EPoint.EXPERIENCE].Should().Be(15, "alone, with no bonus");
        await friend.SyncAsync(ct);
        guest.GetPoint(EPoint.EXPERIENCE).Should().Be(0);
    }

    [Fact]
    public async Task AMemberFarFromTheKill_GetsNothing_TheKillerKeepsTheWholeKill()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (killer, friend, lead, guest) = await PartyOfTwoAsync(server, "Distante", ct);
        await using var _ = killer;
        await using var __ = friend;
        await server.OnTheTickAsync(() => guest.PositionX = lead.PositionX + 20000);
        var dog = server.SpawnMonster(TestServer.WildDog, lead.PositionX + 100, lead.PositionY);
        await killer.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);

        await TestServer.KillAsync(killer, lead, dog, ct, 0);

        var mine = await killer.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.EXPERIENCE] > 0, Timeout, ct);
        mine.Points[(int)EPoint.EXPERIENCE].Should().Be(15);
        await friend.SyncAsync(ct);
        guest.GetPoint(EPoint.EXPERIENCE).Should().Be(0);
    }
}
