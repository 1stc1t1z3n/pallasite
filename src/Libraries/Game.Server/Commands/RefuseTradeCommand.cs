using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

/// <summary>Refuses (or accepts again) to be asked for a trade, for this session: <c>/refuse_trade</c> (F2-25 will keep it with the options)</summary>
[Command("refuse_trade", "Refuse or accept again to be asked for a trade")]
[CommandNoPermission]
public sealed class RefuseTradeCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is not PlayerEntity player) return Task.CompletedTask;
        player.RefusesTrades = !player.RefusesTrades;
        player.SendText(player.RefusesTrades ? Texts.TradesRefusedOn : Texts.TradesRefusedOff);
        return Task.CompletedTask;
    }
}
