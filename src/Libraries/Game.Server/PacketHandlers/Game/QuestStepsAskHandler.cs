using Pallasite.API;
using Pallasite.API.Packets.Quest;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>
/// Our client asks, once after entering the game, for the things its quests ask for (<see cref="QuestStepsAsk"/>, 0xED): from then on the server
/// sends <see cref="QuestSteps"/> for every running quest and for each change. A client that never asks gets nothing.
/// </summary>
internal sealed class QuestStepsAskHandler(Features.GameEvents events) : IGamePacketHandler<QuestStepsAsk>
{
    public Task ExecuteAsync(GamePacketContext<QuestStepsAsk> ctx, CancellationToken token = default)
    {
        // a client may ask a moment too early, before there is a player: ignored, the connection stays
        if (ctx.Connection.Player is not PlayerEntity player || ctx.Connection is not GameConnection connection) return Task.CompletedTask;
        if (player.QuestStepsAnswered) return Task.CompletedTask; // answered once: a second ask does nothing, and so costs nothing
        player.QuestStepsAnswered = true;

        connection.KnowsNewerPackets = true; // it sent a packet of 0xE0 to 0xEF: only then does the server send it one
        player.QuestStepsAsked = true;
        player.FlushQuestSteps(all: true);
        player.Duels.TellBlock(player, line: false); // the notices open with whether he takes duels
        player.TellDungeon(force: true); // in or out, once after the ask
        events.PlayerAskedNotices.Raise(new(player)); // the features tell what they own
        return Task.CompletedTask;
    }
}
