using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

// Staff: put a stun or a slow on a player, and take affects off him. The lengths and the slow's strength are our choice
internal static class StatusCommandHelper
{
    public const int StunSeconds = 5, SlowSeconds = 10, MaxSeconds = 60, SlowPercent = 30;

    public static Task ApplyAsync(CommandContext<StatusOptions> context, IWorld world, bool stun)
    {
        var args = context.Arguments;
        if (world.GetPlayer(args.Target) is not PlayerEntity target)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
            return Task.CompletedTask;
        }

        var seconds = args.Seconds ?? (stun ? StunSeconds : SlowSeconds);
        if (seconds is < 1 or > MaxSeconds)
        {
            context.Player.SendText(Texts.Gm.StatusSeconds, MaxSeconds);
            return Task.CompletedTask;
        }

        var had = stun ? target.IsStunned : target.IsSlowed;
        if (stun) target.StartStun(TimeSpan.FromSeconds(seconds));
        else target.StartSlow(TimeSpan.FromSeconds(seconds), SlowPercent);
        // a dead one, one slowed already, or a longer stun already on
        if (!(stun ? target.IsStunned : target.IsSlowed) || (had && !stun))
        {
            context.Player.SendText(Texts.Gm.StatusNotApplied, target.Name);
            return Task.CompletedTask;
        }

        GmCommandChange.Note($"{target.Name}: {(stun ? "stun" : "slow")} for {seconds} s");
        context.Player.SendText(Texts.Gm.StatusApplied, target.Name, seconds);
        return Task.CompletedTask;
    }
}

[Command("stun", "Stuns a player: /stun <player> [seconds, 5 by default]")]
internal sealed class StunCommand(IWorld world) : ICommandHandler<StatusOptions>
{
    public Task ExecuteAsync(CommandContext<StatusOptions> context) => StatusCommandHelper.ApplyAsync(context, world, stun: true);
}

[Command("slow", "Slows a player: /slow <player> [seconds, 10 by default]")]
internal sealed class SlowCommand(IWorld world) : ICommandHandler<StatusOptions>
{
    public Task ExecuteAsync(CommandContext<StatusOptions> context) => StatusCommandHelper.ApplyAsync(context, world, stun: false);
}

/// <summary>
/// Without a kind: the bad statuses, the good effects of skills and what /affect gave. What an item or the mall gave stays, and so does a
/// chat block (its own command)
/// </summary>
[Command("affect_remove", "Takes affects off a player: /affect_remove <player> [applyType of /affect]")]
internal sealed class AffectRemoveCommand(IWorld world) : ICommandHandler<AffectRemoveOptions>
{
    public Task ExecuteAsync(CommandContext<AffectRemoveOptions> context)
    {
        var args = context.Arguments;
        if (world.GetPlayer(args.Target) is not PlayerEntity target)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
            return Task.CompletedTask;
        }

        EApplyType? only = null;
        if (args.ApplyType is not null)
        {
            if (!Enum.TryParse<EApplyType>(args.ApplyType, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            {
                context.Player.SendText(Texts.Gm.UnknownApply, args.ApplyType);
                return Task.CompletedTask;
            }

            only = parsed;
        }
        else
        {
            target.RemoveBadStatus();
            target.RemoveGoodAffects();
        }

        foreach (var apply in only is { } one ? [one] : Enum.GetValues<EApplyType>())
        {
            target.RemoveAffects(SavedAffectRows.Command + (uint)apply);
        }

        var what = only?.ToString() ?? "all";
        GmCommandChange.Note($"{target.Name}: affects removed ({what})");
        context.Player.SendText(Texts.Gm.AffectsRemoved, target.Name);
        return Task.CompletedTask;
    }
}

internal sealed class StatusOptions
{
    [Value(0, Required = true)] public string Target { get; set; } = "";
    [Value(1)] public int? Seconds { get; set; }
}

internal sealed class AffectRemoveOptions
{
    [Value(0, Required = true)] public string Target { get; set; } = "";
    [Value(1)] public string? ApplyType { get; set; }
}
