using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.Friends;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The boxes of the options window that refuse trades, party and guild invitations, whispers, friend requests and party requests: two bots for each</summary>
public sealed class BlockModeTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private async Task<(HeadlessClient Asker, HeadlessClient Blocker, PlayerEntity Asking, PlayerEntity Blocking)> PairAsync(
        string asker, string blocker, int mask, CancellationToken ct)
    {
        var (a, _) = await server.EnterGameAsync(asker.ToLowerInvariant(), asker, ct);
        var (b, _) = await server.EnterGameAsync(blocker.ToLowerInvariant(), blocker, ct);
        await b.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/setblockmode " + mask }, ct);
        await b.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.COMMAND && m.Message == "setblockmode " + mask, Timeout, ct);
        return (a, b, (PlayerEntity)server.Player(asker), (PlayerEntity)server.Player(blocker));
    }

    [Fact]
    public async Task Exchange_TheBlockerIsNotAskedAndTheAskerIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, b, _, pb) = await PairAsync("BloqTroca1", "BloqTroca2", 1, ct);
        await using var _ = a;
        await using var __ = b;
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == pb.Vid, Timeout, ct);

        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = pb.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Trade.RefusedBy.Format(Language.Pt, "BloqTroca2"), Timeout, ct);
        await b.SyncAsync(ct);
        b.PacketLog.Any(e => !e.Sent && e.Packet is ExchangeReply).Should().BeFalse();
    }

    [Fact]
    public async Task PartyInvite_TheBlockerIsNotAskedAndTheAskerIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, b, _, pb) = await PairAsync("BloqGrupo1", "BloqGrupo2", 2, ct);
        await using var _ = a;
        await using var __ = b;

        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Party.BlocksInvites.Format(Language.Pt, "BloqGrupo2"), Timeout, ct);
        await b.SyncAsync(ct);
        b.PacketLog.Any(e => !e.Sent && e.Packet is PartyInvite).Should().BeFalse();
    }

    [Fact]
    public async Task GuildInvite_TheBlockerIsNotAskedAndTheAskerIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, b, pa, pb) = await PairAsync("BloqGuilda1", "BloqGuilda2", 4, ct);
        await using var _ = a;
        await using var __ = b;
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync("Bloqueios", pa.Player.Id, ct);
        }

        await server.OnTheTickAsync(() => pa.RefreshGuildAsync());
        await a.SendAsync(new GuildInviteIncoming { InvitedPlayerId = pb.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.War.InviteBlocked.Format(Language.Pt), Timeout, ct);
        await b.SyncAsync(ct);
        b.PacketLog.Any(e => !e.Sent && e.Packet is GuildInviteOutgoing).Should().BeFalse();
    }

    [Fact]
    public async Task Whisper_TheBlockerReadsNothingAndTheAskerIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, b, _, _) = await PairAsync("BloqSussurro1", "BloqSussurro2", 8, ct);
        await using var _ = a;
        await using var __ = b;

        await a.SendAsync(new WhisperIncoming { NameTo = "BloqSussurro2", Message = "ola" }, ct);
        await a.WaitForAsync<WhisperOutcoming>(w => w.Type == WhisperType.ERROR &&
                                                    w.Message == Texts.Chat.WhisperBlocked.Format(Language.Pt, "BloqSussurro2"), Timeout, ct);
        await b.SyncAsync(ct);
        b.PacketLog.Any(e => !e.Sent && e.Packet is WhisperOutcoming { Type: WhisperType.CHAT }).Should().BeFalse();
    }

    [Fact]
    public async Task FriendInvite_TheBlockerIsNeverAskedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, b, _, _) = await PairAsync("BloqAmigo1", "BloqAmigo2", 16, ct);
        await using var _ = a;
        await using var __ = b;

        await a.SendAsync(new MessengerAddByName { Name = "BloqAmigo2" }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == "Pedido de amizade enviado a BloqAmigo2.", Timeout, ct);
        await b.SyncAsync(ct);
        b.PacketLog.Any(e => !e.Sent && e.Packet is ChatOutcoming { Message: var m } && m.StartsWith("messenger_auth", StringComparison.Ordinal))
            .Should().BeFalse();
    }

    [Fact]
    public async Task Staff_GetThroughTheBlocksAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, b, pa, pb) = await PairAsync("BloqEquipa1", "BloqEquipa2", 8 | 2, ct);
        await using var _ = a;
        await using var __ = b;
        await server.OnTheTickAsync(() => pa.Groups.Add(Guid.NewGuid())); // a group without the moderation permission: not staff
        await a.SendAsync(new WhisperIncoming { NameTo = "BloqEquipa2", Message = "ola" }, ct);
        await a.WaitForAsync<WhisperOutcoming>(w => w.Type == WhisperType.ERROR, Timeout, ct);

        await server.OnTheTickAsync(() => pa.Groups.Add(PermGroup.OperatorGroup));
        await a.SendAsync(new WhisperIncoming { NameTo = "BloqEquipa2", Message = "ola" }, ct);
        await b.WaitForAsync<WhisperOutcoming>(w => w.Type == WhisperType.STAFF, Timeout, ct);
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
    }

    /// <summary>The life in the party's list follows the player without a hit (here the life was set; the regeneration and the potions take the same path)</summary>
    [Fact]
    public async Task PartyList_FollowsTheLifeOfAMemberAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, b, pa, pb) = await PairAsync("VidaGrupo1", "VidaGrupo2", 0, ct);
        await using var _ = a;
        await using var __ = b;
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);

        await server.OnTheTickAsync(() => pb.Health = pb.GetPoint(EPoint.MAX_HP) / 2);
        var update = await a.WaitForAsync<PartyUpdate>(p => p.Pid == pb.Player.Id && p.PercentHp is > 40 and < 60, Timeout, ct);
        update.PercentHp.Should().BeInRange(49, 51);
    }

    /// <summary>Thirty changes of the life in a second: the party's list gets two updates a second at most (the tick sends it, not the hits)</summary>
    [Fact]
    public async Task PartyList_IsNotSentForEachHitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, b, pa, pb) = await PairAsync("HitGrupo1", "HitGrupo2", 0, ct);
        await using var _ = a;
        await using var __ = b;
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);
        await a.SyncAsync(ct);
        await Task.Delay(700, ct); // the update of the join is behind
        var before = a.PacketLog.Count(e => !e.Sent && e.Packet is PartyUpdate u && u.Pid == pb.Player.Id);
        var life = pb.Health;

        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 30; i++)
        {
            await server.OnTheTickAsync(() => pb.Health -= pb.GetPoint(EPoint.MAX_HP) / 100); // a hit moves the life like this: the tick sends it
            await Task.Delay(30, ct);
        }

        await a.SyncAsync(ct);
        pb.Health.Should().BeLessThan(life, "the hits landed");
        var sent = a.PacketLog.Count(e => !e.Sent && e.Packet is PartyUpdate u && u.Pid == pb.Player.Id) - before;
        sent.Should().BeInRange(1, (int)(clock.Elapsed.TotalSeconds * 2) + 1, "twice a second at most, not thirty");
    }
}
