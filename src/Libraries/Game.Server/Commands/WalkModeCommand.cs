using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("set_walk_mode", "Walk")]
[CommandNoPermission]
public sealed class SetWalkModeCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        (context.Player as PlayerEntity)?.ChooseWalk(true);
        return Task.CompletedTask;
    }
}

[Command("set_run_mode", "Run")]
[CommandNoPermission]
public sealed class SetRunModeCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        (context.Player as PlayerEntity)?.ChooseWalk(false);
        return Task.CompletedTask;
    }
}
