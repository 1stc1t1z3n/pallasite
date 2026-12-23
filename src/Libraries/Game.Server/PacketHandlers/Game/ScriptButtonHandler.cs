using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Packets.Quest;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>
/// The line of a quest in the quest page (CG 66). With bit 31 on the client asks for the info of the line (it gets the title and the counter);
/// without it the line was clicked and the quest says what to do now, as a click on an NPC does: not in a trade or another dialog.
/// An index that is not a quest of the player with a line does nothing.
/// </summary>
public class ScriptButtonHandler(ILogger<ScriptButtonHandler> logger, IOptions<GameOptions>? options = null)
    : IGamePacketHandler<ScriptButton>
{
    private readonly QuestOptions _quests = (options?.Value ?? new GameOptions()).Quests;
    private const uint InfoBit = 0x80000000;

    public Task ExecuteAsync(GamePacketContext<ScriptButton> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is not PlayerEntity player || player.Dead) return Task.CompletedTask;
        var index = ctx.Packet.Index;
        if ((index & InfoBit) != 0)
        {
            if (player.LetterInfoPace.Allow(player.Time, _quests.LetterInfosPerMinute))
            {
                player.QuestOfLetter(index & ~InfoBit)?.SendLetterInfo();
            }

            return Task.CompletedTask;
        }

        if (!player.LetterClickPace.Allow(player.Time, _quests.LetterClicksPerMinute) ||
            player.WhyNot(Activity.Letter) is not null || player.QuestOfLetter(index) is not { } quest)
        {
            return Task.CompletedTask; // too often, busy (a trade, a shop, a dialog...) or not a quest of his: ignored, like the original
        }

        GameEventManager.RunWithoutWaiting(quest.OpenLetterAsync(), logger); // not awaited: the page waits for answers this connection reads
        return Task.CompletedTask;
    }
}
