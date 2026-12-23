using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Packets.Quest;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>
/// The line of a quest in the quest page (CG 66). With bit 31 on the client asks for the info of the line (it gets the title and the counter);
/// without it the line was clicked and the quest says what to do now, as a click on an NPC does: not in a trade or another dialog.
/// An index that is not a quest of the player with a line does nothing.
/// </summary>
public class ScriptButtonHandler(ILogger<ScriptButtonHandler> logger) : IGamePacketHandler<ScriptButton>
{
    private const uint InfoBit = 0x80000000;

    public Task ExecuteAsync(GamePacketContext<ScriptButton> ctx, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Connection.Player is not PlayerEntity player || player.Dead) return Task.CompletedTask;
        var index = ctx.Packet.Index;
        if ((index & InfoBit) != 0)
        {
            player.QuestOfLetter(index & ~InfoBit)?.SendLetterInfo();
            return Task.CompletedTask;
        }

        if (player.CurrentQuest is not null || player.Trade is not null || player.QuestOfLetter(index) is not { } quest)
        {
            return Task.CompletedTask; // in a dialog or a trade, or not a quest of his: ignored, like the original
        }

        GameEventManager.RunWithoutWaiting(quest.OpenLetterAsync(), logger); // not awaited: the page waits for answers this connection reads
        return Task.CompletedTask;
    }
}
