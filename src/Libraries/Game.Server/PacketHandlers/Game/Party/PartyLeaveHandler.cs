using Pallasite.API;
using Pallasite.API.Game.Party;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.API.Packets.Party;
using Pallasite.API.Game.World;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Party;

public class PartyLeaveHandler : IGamePacketHandler<PartyLeave>
{
    private readonly IPartyManager _partyManager;

    public PartyLeaveHandler(IPartyManager partyManager)
    {
        _partyManager = partyManager;
    }

    public Task ExecuteAsync(GamePacketContext<PartyLeave> ctx, CancellationToken token = default)
    {
        var requester = ctx.Connection.Player;
        if (requester is null) return Task.CompletedTask;

        var party = _partyManager.GetPartyByMemberId(requester.Player.Id);
        if (party is null) return Task.CompletedTask;

        // Pid == 0 means self-leave; otherwise it's a kick (leader only)
        var targetId = ctx.Packet.Pid == 0 ? requester.Player.Id : ctx.Packet.Pid;
        if (targetId != requester.Player.Id && party.LeaderId != requester.Player.Id)
        {
            requester.SendText(Texts.Party.LeaderKicksOnly);
            return Task.CompletedTask;
        }

        // Inside a dungeon nobody leaves, is removed or ends the party: refused when the one who asks or the member concerned is inside
        // (for an ending, when anybody online is). A member who is offline has no place to look at
        var world = requester.Map!.World;
        if (party.Members.Any(m => m.Id == targetId) && WhyNot(party, requester, targetId, world) is { } why)
        {
            requester.SendText(why);
            return Task.CompletedTask;
        }

        // Disbands when the leader leaves or only 2 were left; does nothing if the target is not in this party
        var (before, disbanded) = _partyManager.RemoveMember(party, targetId);
        if (before.Count == 0) return Task.CompletedTask;

        if (!disbanded)
        {
            world.GetPlayerByPid(targetId)?.SendText(targetId == requester.Player.Id
                ? Texts.Party.YouLeft
                : Texts.Party.YouWereKicked);
        }

        PartyRules.NotifyRemoval(before, disbanded, targetId, world);
        return Task.CompletedTask;
    }
    // on the map of a guild war a party is left and broken up as outside
    private static bool InDungeon(IPlayerEntity? player) => (player as PlayerEntity)?.CopyPlace is { Map.ForGuildWar: false };

    /// <summary>The text of the refusal, or null: the one who asks, or the member concerned, is inside a dungeon (an ending: anybody online is)</summary>
    private static Text? WhyNot(PartyData party, IPlayerEntity requester, uint targetId, IWorld world)
    {
        var selfLeave = targetId == requester.Player.Id;
        if (party.LeaderId == targetId || party.Members.Count <= 2)
        {
            // the party ends: every member who is in the game counts
            if (InDungeon(requester)) return Texts.Party.InDungeonDisband;
            foreach (var member in party.Members)
            {
                if (InDungeon(world.GetPlayerByPid(member.Id))) return Texts.Party.InDungeonDisband;
            }

            return null;
        }

        return InDungeon(requester) || InDungeon(world.GetPlayerByPid(targetId))
            ? selfLeave ? Texts.Party.InDungeonLeave : Texts.Party.InDungeonKick
            : null;
    }
}
