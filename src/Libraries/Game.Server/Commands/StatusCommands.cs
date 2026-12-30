using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

// Staff: put a stun or a slow on a player, and take affects off him. The lengths and the slow's strength are our choice
internal static class StatusCommandHelper
{
    public const int StunSeconds = 30, SlowSeconds = 30, MaxSeconds = 60, SlowPercent = 30;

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

        // nothing for the dead, for one who has it already or for one an item makes immune
        var on = stun ? target.IsStunned : target.IsSlowed;
        if (on || target.Dead || target.IsImmune(stun ? Entity.ImmuneStun : Entity.ImmuneSlow))
        {
            context.Player.SendText(Texts.Gm.StatusNotApplied, target.Name);
            return Task.CompletedTask;
        }

        if (stun) target.StartStun(TimeSpan.FromSeconds(seconds));
        else target.StartSlow(TimeSpan.FromSeconds(seconds), SlowPercent);
        GmCommandChange.Note($"{target.Name}: {(stun ? "stun" : "slow")} for {seconds} s");
        context.Player.SendText(Texts.Gm.StatusApplied, target.Name, seconds);
        return Task.CompletedTask;
    }
}

[Command("stun", "Stuns a player: /stun <player> [seconds, 30 by default]")]
internal sealed class StunCommand(IWorld world) : ICommandHandler<StatusOptions>
{
    public Task ExecuteAsync(CommandContext<StatusOptions> context) => StatusCommandHelper.ApplyAsync(context, world, stun: true);
}

[Command("slow", "Slows a player: /slow <player> [seconds, 30 by default]")]
internal sealed class SlowCommand(IWorld world) : ICommandHandler<StatusOptions>
{
    public Task ExecuteAsync(CommandContext<StatusOptions> context) => StatusCommandHelper.ApplyAsync(context, world, stun: false);
}

/// <summary>
/// With no kind it lists what is on the player. <c>all</c> takes off the bad statuses, the good effects of skills and what /affect gave; what
/// an item or the mall gave stays, and so does a chat block (its own command). A kind takes off what /affect gave of it
/// </summary>
[Command("affect_remove", "Lists or takes off a player's affects: /affect_remove <player> [all or an applyType of /affect]")]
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

        if (args.ApplyType is null)
        {
            var on = target.AffectsNow();
            if (on.Count == 0) context.Player.SendText(Texts.Gm.NoAffects, target.Name);
            foreach (var line in on) context.Player.SendChatInfo(line);
            return Task.CompletedTask;
        }

        EApplyType? only = null;
        if (!args.ApplyType.Equals("all", StringComparison.OrdinalIgnoreCase))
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
