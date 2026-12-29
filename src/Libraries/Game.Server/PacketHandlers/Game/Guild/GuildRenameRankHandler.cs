using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

public class GuildRenameRankHandler : IGamePacketHandler<GuildRenameRank>
{
    private readonly IGuildManager _guildManager;

    public GuildRenameRankHandler(IGuildManager guildManager)
    {
        _guildManager = guildManager;
    }

    public async Task ExecuteAsync(GamePacketContext<GuildRenameRank> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player!.Player.GuildId is not { } guildId)
        {
            ctx.Connection.Player.SendText(Texts.Guild.NotInGuild);
            return;
        }

        if (!await ctx.Connection.Player!.IsStillMemberAsync(_guildManager, token)) return;

        if (!await ctx.Connection.Player!.OwnsGuildAsync(_guildManager, token) ||
            ctx.Connection.Player.Player.GuildId != guildId) // still the guild he asked about
        {
            ctx.Connection.Player.SendText(Texts.Guild.NoRenamePermission);
            return;
        }

        if (ctx.Packet.Position == GuildConstants.LEADER_RANK_POSITION)
        {
            ctx.Connection.Player.SendText(Texts.Guild.LeaderRankNameLocked);
            return;
        }

        if (ctx.Packet.Position is < GuildConstants.LEADER_RANK_POSITION or > GuildConstants.RANKS_LENGTH) return; // no such rank

        var name = PlayerText.Clean(ctx.Packet.Name);
        if (string.IsNullOrWhiteSpace(name)) return; // no rank without a name

        await _guildManager.RenameRankAsync(guildId, ctx.Packet.Position, name, token);
        var ranks = await _guildManager.GetRanksAsync(guildId, token);
        ctx.Connection.SendGuildRanks(ranks);
    }
}
