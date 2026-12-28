using Pallasite.API.Game.Types;
using Pallasite.API;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Marks;

namespace Pallasite.Game.PacketHandlers;

[PacketPhase(EPhase.HANDSHAKE)]
internal sealed class MarkLoginHandler(MarkService marks) : IGamePacketHandler<MarkLogin>
{
    public async Task ExecuteAsync(GamePacketContext<MarkLogin> ctx, CancellationToken token = default)
    {
        if (ctx.Connection is not GameConnection connection) return;
        if (await marks.OpenAsync(ctx.Packet.Handle, ctx.Packet.Key) is not var (account, sessionKey))
        {
            connection.Close();
            return;
        }

        connection.BecomeMark(account, sessionKey);
    }
}

// in the login phase, and on a mark connection only: any other has nothing to do with them
[PacketPhase(EPhase.LOGIN)]
internal sealed class MarkRequestHandler(MarkService marks) : IGamePacketHandler<MarkIndexRequest>, IGamePacketHandler<MarkSheetRequest>,
    IGamePacketHandler<MarkUpload>
{
    public async Task ExecuteAsync(GamePacketContext<MarkUpload> ctx, CancellationToken token = default)
    {
        if (await MayAskAsync(ctx.Connection) is { Mark: var (account, _) }) await marks.UploadAsync(account, ctx.Packet.GuildId, ctx.Packet.Picture);
    }

    public async Task ExecuteAsync(GamePacketContext<MarkIndexRequest> ctx, CancellationToken token = default)
    {
        if (await MayAskAsync(ctx.Connection) is { } connection) connection.Send(await marks.IndexAsync());
    }

    public async Task ExecuteAsync(GamePacketContext<MarkSheetRequest> ctx, CancellationToken token = default)
    {
        if (await MayAskAsync(ctx.Connection) is { } connection) connection.Send(await marks.SheetAsync(ctx.Packet.Sheet, ctx.Packet.BlockCrcs));
    }

    private async Task<GameConnection?> MayAskAsync(object asking)
    {
        if (asking is not GameConnection { Mark: var (account, sessionKey) } connection) return null;
        if (await marks.MayAskAsync(account, sessionKey)) return connection;
        connection.Close();
        return null;
    }
}
