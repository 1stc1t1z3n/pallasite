using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types;
using Pallasite.Core.Networking;
using Pallasite.API;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Marks;

namespace Pallasite.Game.PacketHandlers;

[PacketPhase(EPhase.HANDSHAKE)]
internal sealed class MarkLoginHandler(MarkService marks, ICacheManager cache, IOptionsMonitor<HostingOptions> hosting)
    : IGamePacketHandler<MarkLogin>
{
    public async Task ExecuteAsync(GamePacketContext<MarkLogin> ctx, CancellationToken token = default)
    {
        if (ctx.Connection is not GameConnection connection) return;
        var (wrong, session) = await marks.OpenAsync(ctx.Packet.Handle, ctx.Packet.Key);
        if (session is var (account, sessionKey))
        {
            connection.BecomeMark(account, sessionKey);
            return;
        }

        connection.Close();
        if (!wrong) return;
        // S2-09, as a refused TokenLogin: it counts on the address's login failures
        var limits = hosting.Get(HostingOptions.MODE_GAME);
        await LoginFailures.CountAsync(cache.Shared, LoginFailures.IpKey(connection.RemoteIpAddress), limits.MaxLoginFailuresPerIp,
            limits.LoginLockout);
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
