using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.API.Game.Types;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("who", "Sends player counts for the current server core, each empire and total across all server cores")]
public class WhoCommand : ICommandHandler
{
    private readonly IGameServer _server;

    public WhoCommand(IGameServer server)
    {
        _server = server;
    }

    public Task ExecuteAsync(CommandContext context)
    {
        var everybody = context.Player.Map!.World.GetPlayers();
        var players = everybody.Where(x => x is not PlayerEntity { StaffWatching: true }).ToList(); // who watches is not counted
        var allPlayers = players.Count;
        var empire1Count = players.Count(x => x.Empire == EEmpire.SHINSOO);
        var empire2Count = players.Count(x => x.Empire == EEmpire.CHUNJO);
        var empire3Count = players.Count(x => x.Empire == EEmpire.JINNO);
        var thisServer = _server.Connections.Length - (everybody.Count - players.Count);

        context.Player.SendText(Texts.Gm.WhoPlayers, allPlayers, thisServer);
        context.Player.SendText(Texts.Gm.WhoEmpires, empire1Count, empire2Count, empire3Count);

        return Task.CompletedTask;
    }
}
