using Pallasite.API;
using Pallasite.API.Packets.Quest;
using Pallasite.API.PluginTypes;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>The bag place picked in a quest's dialogue (CG 114): given to the dialogue that waits for it, ignored otherwise</summary>
public class ScriptSelectItemHandler : IGamePacketHandler<ScriptSelectItem>
{
    public Task ExecuteAsync(GamePacketContext<ScriptSelectItem> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return Task.CompletedTask;
        }

        if (player.CurrentQuest is Quest.Quest quest) quest.Pick(ctx.Packet.Selection);
        return Task.CompletedTask;
    }
}
