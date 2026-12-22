using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

/// <summary>Sorts the bag by kind, item and count, joining the stacks that may join: <c>/sort_bag</c> (the button of the client's bag, S2-67)</summary>
[Command("sort_bag", "Sort the bag")]
[CommandNoPermission]
public sealed class SortBagCommand : ICommandHandler
{
    public async Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is PlayerEntity player) await player.SortBagAsync();
    }
}
