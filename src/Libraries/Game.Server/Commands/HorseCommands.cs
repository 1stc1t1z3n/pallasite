using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

/// <summary>The keys of the client (docs/design/horse.md): mount; Ctrl+G or Ctrl+H send one of these</summary>
[Command("user_horse_ride", "Get on your horse")]
[Command("ride", "Get on your horse")]
[CommandNoPermission]
public class HorseRideCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is not PlayerEntity player) return Task.CompletedTask;
        // the key mounts and dismounts: in the saddle it gets him off
        if ((player.MountVnum != 0 ? player.TryGetOffHorse() : player.GetOnHorse()) is { } why) player.SendText(why);
        return Task.CompletedTask;
    }
}

[Command("user_horse_back", "Get off your horse")]
[Command("unmount", "Get off your horse")]
[CommandNoPermission]
public class HorseDismountCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is not PlayerEntity player) return Task.CompletedTask;
        // Ctrl+B: gets off if he rides, and sends the called horse home
        if (player.TryGetOffHorse() is { } why) player.SendText(why);
        else if (player.CalledHorse is not null)
        {
            player.DismissHorse();
            player.SendText(Texts.Horse.SentAway);
        }

        return Task.CompletedTask;
    }
}

/// <summary>Staff: gives himself a horse of a level, 1 to 30 (0 takes it away), until the quests give it</summary>
[Command("horse", "Give yourself a horse of level 0 to 30")]
public class HorseCommand : ICommandHandler<HorseCommandOptions>
{
    public Task ExecuteAsync(CommandContext<HorseCommandOptions> context)
    {
        if (context.Player is not PlayerEntity player) return Task.CompletedTask;
        var level = context.Arguments.Level;
        if (level > HorseRules.MaxLevel)
        {
            player.SendText(Texts.Horse.BadLevel, HorseRules.MaxLevel);
            return Task.CompletedTask;
        }

        player.GiveHorse(level);
        player.SendText(level == 0 ? Texts.Horse.Taken : Texts.Horse.Given, level);
        return Task.CompletedTask;
    }
}

public class HorseCommandOptions
{
    [Value(0, Required = true)] public byte Level { get; set; }
}
