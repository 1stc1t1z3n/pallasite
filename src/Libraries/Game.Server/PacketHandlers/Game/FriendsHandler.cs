using Pallasite.API;
using Pallasite.API.Packets.Friends;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Friends;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>The friends list (S2-61): the client's three requests; the answer to a request is a chat command (<c>messenger_auth</c>)</summary>
internal sealed class FriendsHandler(FriendsManager friends) :
    IGamePacketHandler<MessengerAddByVid>,
    IGamePacketHandler<MessengerAddByName>,
    IGamePacketHandler<MessengerRemove>
{
    public Task ExecuteAsync(GamePacketContext<MessengerAddByVid> ctx, CancellationToken token = default) =>
        ctx.Connection.Player is { } player ? friends.AskByVidAsync(player, ctx.Packet.Vid) : Task.CompletedTask;

    public Task ExecuteAsync(GamePacketContext<MessengerAddByName> ctx, CancellationToken token = default) =>
        ctx.Connection.Player is { } player ? friends.AskByNameAsync(player, ctx.Packet.Name) : Task.CompletedTask;

    public Task ExecuteAsync(GamePacketContext<MessengerRemove> ctx, CancellationToken token = default) =>
        ctx.Connection.Player is { } player ? friends.RemoveAsync(player, ctx.Packet.Name) : Task.CompletedTask;
}
