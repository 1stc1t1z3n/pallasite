using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;

namespace Pallasite.Game.Commands;

[Command("user", "List all currently connected players to this server instance")]
public class UserCommand : ICommandHandler
{
    private readonly IGameServer _server;

    public UserCommand(IGameServer server)
    {
        _server = server;
    }

    public Task ExecuteAsync(CommandContext context)
    {
        var message = string.Join("\n",
            _server.Connections.Select(x => $"Lv{x.Player!.GetPoint(EPoint.LEVEL)} {x.Player!.Name}"));

        context.Player.SendChatInfo(message);
        return Task.CompletedTask;
    }
}
