using Pallasite.API;
using Pallasite.API.Packets.Quest;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>
/// Our client asks, once after entering the game, for the things its quests ask for (<see cref="QuestStepsAsk"/>, 0xED): from then on the server
/// sends <see cref="QuestSteps"/> for every running quest and for each change. A client that never asks gets nothing.
/// </summary>
internal sealed class QuestStepsAskHandler : IGamePacketHandler<QuestStepsAsk>
{
    public Task ExecuteAsync(GamePacketContext<QuestStepsAsk> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is not PlayerEntity player || ctx.Connection is not GameConnection connection)
        {
            ctx.Connection.Close();
            return Task.CompletedTask;
        }

        connection.KnowsNewerPackets = true; // it sent a packet of 0xE0 to 0xEF: only then does the server send it one
        player.QuestStepsAsked = true;
        player.FlushQuestSteps(all: true);
        return Task.CompletedTask;
    }
}
