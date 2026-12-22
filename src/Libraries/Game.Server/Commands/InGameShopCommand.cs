using Microsoft.Extensions.Options;
using Pallasite.API.Game;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Commands;

[Command("in_game_mall", "Opens the in-game item shop webpage")]
[CommandNoPermission]
internal class InGameShopCommand : ICommandHandler
{
    private readonly GameOptions _options;

    public InGameShopCommand(IOptions<GameOptions> options)
    {
        _options = options.Value;
    }

    public Task ExecuteAsync(CommandContext context)
    {
        context.Player.SendChatCommand($"mall {_options.InGameShop}");
        return Task.CompletedTask;
    }
}