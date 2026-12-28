using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

/// <summary>The keys of the client (docs/design/horse.md): mount; Ctrl+G or Ctrl+H send one of these</summary>
[Command("user_horse_ride", "Get on your horse")]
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

/// <summary>Ctrl+F: feeds the horse with the first food in the bag that suits it</summary>
[Command("user_horse_feed", "Feed your horse")]
[CommandNoPermission]
public class HorseFeedCommand : ICommandHandler
{
    public async Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is not PlayerEntity player || !player.FeedPace.Allow(player.Time, 20)) return; // 20 a minute
        if (await player.FeedHorseAsync(null) is { } why) player.SendText(why);
    }
}

/// <summary>Staff: gets on his horse from anywhere, without calling it, until the quests give the seal</summary>
[Command("ride", "Get on your horse without calling it")]
public class HorseStaffRideCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is not PlayerEntity player) return Task.CompletedTask;
        if ((player.MountVnum != 0 ? player.TryGetOffHorse() : player.GetOnHorse(anywhere: true)) is { } why) player.SendText(why);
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
    public async Task ExecuteAsync(CommandContext<HorseCommandOptions> context)
    {
        if (context.Player is not PlayerEntity player) return;
        var level = context.Arguments.Level;
        if (level > HorseRules.MaxLevel)
        {
            player.SendText(Texts.Horse.BadLevel, HorseRules.MaxLevel);
            return;
        }

        var before = player.Player.HorseLevel;
        player.GiveHorse(level);
        GmCommandChange.Note($"{player.Name}: horse level {before} -> {level}");
        player.SendText(level == 0 ? Texts.Horse.Taken : Texts.Horse.Given, level);
        // until the quest of the horse exists: the seal of that kind, if he has none, so that he can call it
        if (level > 0 && !player.Inventory.Items.Any(i => !i.IsKey && HorseRules.IsSeal(i.ItemId)))
        {
            var seal = new Pallasite.API.Core.Models.ItemInstance { ItemId = (uint)(50051 + HorseRules.Kind(level)), Count = 1, PlayerId = player.Player.Id };
            if (await PlayerEntity.GiveAsync(player, seal)) GmCommandChange.Note($"given item {seal.ItemId} x1");
            else player.SendText(Texts.Gm.NoRoom);
        }
    }
}

public class HorseCommandOptions
{
    [Value(0, Required = true)] public byte Level { get; set; }
}
