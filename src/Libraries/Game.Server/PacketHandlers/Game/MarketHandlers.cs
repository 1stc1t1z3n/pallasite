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
internal sealed class MarketHandlers(MarketService market, TimeProvider time) :
    IGamePacketHandler<MarketAct>,
    IGamePacketHandler<MarketQuote>,
    IGamePacketHandler<MarketSearch>,
    IGamePacketHandler<MarketOwn>,
    IGamePacketHandler<MarketOpen>
{
    public Task ExecuteAsync(GamePacketContext<MarketAct> ctx, CancellationToken token = default) =>
        RunAsync(ctx.Connection, p => market.ActAsync(p, ctx.Packet));

    public Task ExecuteAsync(GamePacketContext<MarketQuote> ctx, CancellationToken token = default) =>
        RunAsync(ctx.Connection, p => market.QuoteAsync(p, ctx.Packet.Request, ctx.Packet.Number));

    public Task ExecuteAsync(GamePacketContext<MarketSearch> ctx, CancellationToken token = default) =>
        RunAsync(ctx.Connection, p => market.SearchAsync(p, ctx.Packet, time.GetUtcNow().UtcDateTime));

    public Task ExecuteAsync(GamePacketContext<MarketOwn> ctx, CancellationToken token = default) =>
        RunAsync(ctx.Connection, p => market.OwnAsync(p, ctx.Packet.Request, ctx.Packet.Kind));

    public Task ExecuteAsync(GamePacketContext<MarketOpen> ctx, CancellationToken token = default) =>
        RunAsync(ctx.Connection, p => market.OpenAsync(p, ctx.Packet.Request));

    private static Task RunAsync(IGameConnection connection, Func<PlayerEntity, Task> work)
    {
        if (connection is GameConnection game) game.KnowsNewerPackets = true; // it sent a packet of 0xE0 to 0xEF: only then does the server send it one
        if (connection.Player is not PlayerEntity player)
        {
            connection.Close();
            return Task.CompletedTask;
        }

        return work(player);
    }
}
