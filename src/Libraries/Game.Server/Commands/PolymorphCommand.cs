using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

/// <summary>Staff: <c>/polymorph 0</c> ends the form of the player (for tests and for support); a monster's vnum turns him into it for the base time</summary>
[Command("polymorph", "Turn into a monster (a vnum), or end the form (0)")]
public class PolymorphCommand : ICommandHandler<PolymorphCommandOptions>
{
    public Task ExecuteAsync(CommandContext<PolymorphCommandOptions> context)
    {
        if (context.Player is not PlayerEntity player) return Task.CompletedTask;
        player.EndForm();
        if (context.Arguments.Vnum != 0 && player.StaffForm(context.Arguments.Vnum) is { } why) player.SendText(why);
        return Task.CompletedTask;
    }
}

public class PolymorphCommandOptions
{
    [Value(0, Required = true, HelpText = "The monster's vnum, or 0 to end the form")]
    public uint Vnum { get; set; }
}
