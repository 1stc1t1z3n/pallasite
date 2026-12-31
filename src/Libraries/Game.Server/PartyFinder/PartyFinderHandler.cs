using Pallasite.API;
using Pallasite.API.Packets.Finder;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PartyFinding;

/// <summary>
/// The packets of the party finder (docs/design/social/party-finder.md, section 6, PF-02): what the window asks and does. The handlers are always
/// registered; with the switch off they answer "closed", because an unknown header would close the connection. The server sends these packets only
/// on a connection that already sent one (the original client never does), and nothing without a question except the end of an ask.
/// An invalid packet counts on the abuse counter of the connection; a refusal by the rules, or a late click on a listing that ended less than a minute ago, does not.
/// </summary>
internal sealed class PartyFinderHandler(PartyFinder finder) : IGamePacketHandler<PartyFinderGet>, IGamePacketHandler<PartyFinderAct>
{
    public Task ExecuteAsync(GamePacketContext<PartyFinderGet> ctx, CancellationToken token = default)
    {
        if (Begin(ctx.Connection) is not { } player) return Task.CompletedTask;
        var request = ctx.Packet.Request;
        if (!finder.Enabled)
        {
            FinderPackets.Send(player, Reply(request, new FinderResult(FinderCode.Closed)));
            return Task.CompletedTask;
        }

        if (!finder.AllowGet(player.Player.AccountId))
        {
            FinderPackets.Send(player, Reply(request, new FinderResult(FinderCode.TryLater)));
            return Task.CompletedTask;
        }

        if (PartyFinderHost.Describe(player) is not { } me) return Task.CompletedTask;
        switch (ctx.Packet.Kind)
        {
            case FinderGetKind.Open:
                FinderPackets.SendTargets(player, finder, me, request);
                FinderPackets.SendMine(player, finder, me, request);
                break;
            case FinderGetKind.MyParty:
                FinderPackets.SendMine(player, finder, me, request);
                break;
            case FinderGetKind.Parties when ctx.Packet.Target < finder.Targets.Count:
                if (!FinderPackets.SendParties(player, finder, me, request, ctx.Packet.Target, ctx.Packet.Page))
                {
                    // a list that got shorter since the window read it: gone, no abuse; a page no list could ever have is invalid
                    if (ctx.Packet.Page < PartyFinder.MaxListings / PartyFinderParties.PerPage) FinderPackets.Send(player, Reply(request, new FinderResult(FinderCode.Gone)));
                    else Invalid(player, request, FinderCode.BadRequest);
                }
                break;
            case FinderGetKind.Drops:
                FinderPackets.SendDrops(player, finder, request, ctx.Packet.Target, me);
                break;
            case FinderGetKind.Parties:
                Invalid(player, request, FinderCode.NoTarget);
                break;
            default:
                Invalid(player, request, FinderCode.BadRequest);
                break;
        }

        return Task.CompletedTask;
    }

    public Task ExecuteAsync(GamePacketContext<PartyFinderAct> ctx, CancellationToken token = default)
    {
        if (Begin(ctx.Connection) is not { } player) return Task.CompletedTask;
        var (request, number) = (ctx.Packet.Request, ctx.Packet.Number);
        if (!finder.Enabled)
        {
            FinderPackets.Send(player, Reply(request, new FinderResult(FinderCode.Closed)));
            return Task.CompletedTask;
        }

        if (PartyFinderHost.Describe(player) is not { } me) return Task.CompletedTask;
        var account = player.Player.AccountId;
        FinderResult? result = ctx.Packet.Kind switch
        {
            FinderActKind.List => finder.List(me, ctx.Packet.Target),
            FinderActKind.Stop => finder.Stop(me.Pid),
            FinderActKind.Ask => finder.AskToJoin(me, number),
            FinderActKind.Withdraw => finder.Withdraw(account),
            FinderActKind.Accept => finder.Accept(me, number),
            FinderActKind.Refuse => number == 0 ? finder.RefuseAll(me.Pid) : finder.Refuse(me.Pid, number), // 0: refuse all
            FinderActKind.HideName => finder.HideName(me.Pid, true),
            FinderActKind.ShowName => finder.HideName(me.Pid, false),
            _ => null,
        };
        if (result is not { } done)
        {
            Invalid(player, request, FinderCode.BadRequest);
            return Task.CompletedTask;
        }

        if (done.CountsAsAbuse) Count(player);
        FinderPackets.Send(player, Reply(request, done));
        if (done.Ok) FinderPackets.SendMine(player, finder, me, request); // something changed: what the window shows of his party
        return Task.CompletedTask;
    }

    /// <summary>The player of a connection that sends a packet of the finder, who from now on may be sent them</summary>
    private static PlayerEntity? Begin(IGameConnection connection)
    {
        if (connection is not GameConnection game || connection.Player is not PlayerEntity player) return null;
        game.KnowsNewerPackets = true;
        return player;
    }

    private static PartyFinderReply Reply(uint request, FinderResult result) =>
        new() { Request = request, Code = (ushort)result.Code, Ok = (byte)(result.Ok ? 1 : 0), Number = result.Number };

    private static void Invalid(PlayerEntity player, uint request, FinderCode code)
    {
        Count(player);
        FinderPackets.Send(player, Reply(request, new FinderResult(code)));
    }

    private static void Count(PlayerEntity player) => (player.Connection as GameConnection)?.CountInvalidPacket();
}
