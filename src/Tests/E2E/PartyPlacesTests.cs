using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// B2-39, notice kind 5: where the members of a party are who are out of sight. A member who walks beyond the view distance is told to the leader's client
/// (that asked for notices) with his id and place; when he is near again an empty one ends it; a client that never asked is told nothing.
/// </summary>
public sealed class PartyPlacesTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static Task<Notice> PlacesAsync(HeadlessClient bot, Func<byte[], bool> match, CancellationToken ct) =>
        bot.WaitForAsync<Notice>(n => n.Kind == Notice.KindPartyPlaces && match(n.Payload.ToArray()), Timeout, ct);

    /// <summary>The wiring of the rule: the receiver is in a duel (as in an arena match or a guild war), so a far member of his party is not told</summary>
    [Fact]
    public async Task AReceiverInADuel_IsTold_Nothing_EvenOfAFarMemberAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (leadBot, _) = await server.EnterGameAsync("duelplace", "DuelPlace", ct);
        await using var _a = leadBot;
        var (guestBot, _) = await server.EnterGameAsync("duelmate", "DuelMate", ct);
        await using var _b = guestBot;
        var (otherBot, _) = await server.EnterGameAsync("dueloth", "DuelOther", ct);
        await using var _c = otherBot;
        var lead = (PlayerEntity)server.Player("DuelPlace");
        var guest = (PlayerEntity)server.Player("DuelMate");
        await leadBot.SendAsync(new PartyInviteRequest { Vid = guest.Vid }, ct);
        await guestBot.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guestBot.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await leadBot.WaitForAsync<PartyLink>(p => p.Pid == guest.Player.Id, Timeout, ct);
        await leadBot.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
        await leadBot.ChatAsync("/pvp DuelOther", ct);
        await otherBot.ChatAsync("/pvp DuelPlace", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(lead.InDuel), "the duel", Timeout, ct);

        await server.OnTheTickAsync(() => guest.Move(lead.PositionX + 15_000, lead.PositionY));
        await Task.Delay(TimeSpan.FromSeconds(6), ct); // three looks of the notice

        leadBot.PacketLog.Any(e => !e.Sent && e.Packet is Notice { Kind: Notice.KindPartyPlaces }).Should().BeFalse("a position told in a duel is a position seen");
    }

    [Fact]
    public async Task AMemberOutOfSight_IsTold_WithHisPlace_AndEndedWhenHeIsNearAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (leadBot, _) = await server.EnterGameAsync("placelead", "PlaceLead", ct);
        await using var _a = leadBot;
        var (guestBot, _) = await server.EnterGameAsync("placeguest", "PlaceGuest", ct);
        await using var _b = guestBot;
        var lead = (PlayerEntity)server.Player("PlaceLead");
        var guest = (PlayerEntity)server.Player("PlaceGuest");
        await leadBot.SendAsync(new PartyInviteRequest { Vid = guest.Vid }, ct);
        await guestBot.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guestBot.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await leadBot.WaitForAsync<PartyLink>(p => p.Pid == guest.Player.Id, Timeout, ct);
        await leadBot.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct); // the guest never asks

        var told = PlacesAsync(leadBot, p => p[0] == 1, ct);
        await server.OnTheTickAsync(() => guest.Move(lead.PositionX + 15_000, lead.PositionY));
        var payload = (await told).Payload.ToArray();

        payload.Length.Should().Be(Notice.PartyPlacesFixed + Notice.PartyPlaceSize);
        payload[1].Should().Be(Notice.PartyPlaceSize);
        BitConverter.ToUInt32(payload, 2).Should().Be(guest.Player.Id);
        BitConverter.ToInt32(payload, 6).Should().Be(lead.PositionX + 15_000);
        BitConverter.ToInt32(payload, 10).Should().Be(lead.PositionY);

        var ended = PlacesAsync(leadBot, p => p[0] == 0, ct);
        await server.OnTheTickAsync(() => guest.Move(lead.PositionX + 100, lead.PositionY));
        (await ended).Payload.Count.Should().Be(Notice.PartyPlacesFixed, "nobody out of sight any more: told once, empty");

        guestBot.PacketLog.Any(e => !e.Sent && e.Packet is Notice { Kind: Notice.KindPartyPlaces }).Should().BeFalse("his client never asked for notices");
    }
}
