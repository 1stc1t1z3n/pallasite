using CommandLine;
using Pallasite.API.Core.Models;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

// Client sends "/stat_val st|ht|dx|iq [count]" from the character window + button.
// Normal click: count=1. Ctrl+click: count=10.
// Like the original (S2-06): only st/ht/dx/iq, up to 90 each, any count above 0 (limited by the points left and by 90),
// and never while transformed.
[Command("stat_val", "Adds status points via client stat name (st/ht/dx/iq)")]
[Command("stat", "Adds a status point (st/ht/dx/iq)")]
[CommandNoPermission]
public class StatValCommand : ICommandHandler<StatValCommandOptions>
{
    internal const uint StatMax = 90;

    internal static readonly Dictionary<string, EPoint> StatMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["st"] = EPoint.ST,
        ["ht"] = EPoint.HT,
        ["dx"] = EPoint.DX,
        ["iq"] = EPoint.IQ,
    };

    /// <summary>
    /// The status points the player has put in a stat: the base, without the strength and dexterity of worn items and food
    /// (<c>GetPoint</c> has them) and without a horse's. The commands decide about points spent with this
    /// </summary>
    internal static uint OwnStat(PlayerData data, EPoint point) => point switch
    {
        EPoint.ST => data.St,
        EPoint.HT => data.Ht,
        EPoint.DX => data.Dx,
        _ => data.Iq,
    };

    public Task ExecuteAsync(CommandContext<StatValCommandOptions> context)
    {
        if (!StatMap.TryGetValue(context.Arguments.StatName, out var point) || context.Arguments.Count <= 0)
            return Task.CompletedTask;

        if (context.Player is PlayerEntity { IsPolymorphed: true })
        {
            context.Player.SendText(Texts.Commands.StatusWhileTransformed);
            return Task.CompletedTask;
        }

        // GetPoint returns uint: casting to int turns values above int.MaxValue negative
        var available = context.Player.GetPoint(EPoint.STATUS_POINTS);
        if (available == 0)
            return Task.CompletedTask;

        var current = OwnStat(context.Player.Player, point); // the points spent, not what he wears or eats
        if (current >= StatMax)
            return Task.CompletedTask;

        var count = Math.Min((uint)context.Arguments.Count, available);
        count = Math.Min(count, StatMax - current);

        context.Player.AddPoint(point, (int)count);
        context.Player.AddPoint(EPoint.STATUS_POINTS, -(int)count);
        context.Player.SendPoints();
        return Task.CompletedTask;
    }
}

public class StatValCommandOptions
{
    [Value(0)] public string StatName { get; set; } = "";
    [Value(1)] public int Count { get; set; } = 1;
}
