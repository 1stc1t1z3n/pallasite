using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Packets.Market;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Market;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>
/// The packets of the market window (ME5, ours: 0xE0 to 0xE4). Each is a request with a number and is answered with one reply. The work is
/// the one of the commands; the world is read and changed in <see cref="MarketService"/>, with the database read off the tick.
/// </summary>
internal sealed class MarketHandlers(MarketService market, TimeProvider time, ILogger<MarketHandlers>? logger = null) :
    IGamePacketHandler<MarketAct>,
    IGamePacketHandler<MarketQuote>,
    IGamePacketHandler<MarketSearch>,
    IGamePacketHandler<MarketOwn>,
    IGamePacketHandler<MarketOpen>
{
    public Task ExecuteAsync(GamePacketContext<MarketAct> ctx, CancellationToken token = default) =>
        RunAsync(ctx.Connection, ctx.Packet.Request, p => market.ActAsync(p, ctx.Packet));

    public Task ExecuteAsync(GamePacketContext<MarketQuote> ctx, CancellationToken token = default) =>
        RunAsync(ctx.Connection, ctx.Packet.Request, p => market.QuoteAsync(p, ctx.Packet.Request, ctx.Packet.Number));

    public Task ExecuteAsync(GamePacketContext<MarketSearch> ctx, CancellationToken token = default) =>
        RunAsync(ctx.Connection, ctx.Packet.Request, p => market.SearchAsync(p, ctx.Packet, time.GetUtcNow().UtcDateTime));

    public Task ExecuteAsync(GamePacketContext<MarketOwn> ctx, CancellationToken token = default) =>
        RunAsync(ctx.Connection, ctx.Packet.Request, p => market.OwnAsync(p, ctx.Packet.Request, ctx.Packet.Kind));

    public Task ExecuteAsync(GamePacketContext<MarketOpen> ctx, CancellationToken token = default) =>
        RunAsync(ctx.Connection, ctx.Packet.Request, p => market.OpenAsync(p, ctx.Packet.Request));

    /// <summary>
    /// The work of one request. When it throws (a database error, the first copy that does not load) the window gets one reply, "failed": a request
    /// never waits for ever for an answer that will not come.
    /// </summary>
    private async Task RunAsync(IGameConnection connection, uint request, Func<PlayerEntity, Task> work)
    {
        if (connection.Player is not PlayerEntity player)
        {
            connection.Close();
            return;
        }

        if (connection is GameConnection game) game.KnowsNewerPackets = true; // it sent a packet of 0xE0 to 0xEF: only then does the server send it one
        if (player.RefuseInQuiz())
        {
            connection.Send(new MarketReply { Request = request, Code = (ushort)MarketCode.Failed, Ok = 0 });
            return;
        }

        try
        {
            await work(player);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger?.LogError(e, "A market request of {Player} failed", player.Player.Id);
            connection.Send(new MarketReply { Request = request, Code = (ushort)MarketCode.Failed, Ok = 0 });
        }
    }
}
