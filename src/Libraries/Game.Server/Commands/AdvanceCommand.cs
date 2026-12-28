using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Commands;

[Command("advance", "Advances the level of the current player or of another player")]
[Command("a", "Advances the level of the current player or of another player")]
public class AdvanceCommand : ICommandHandler<AdvanceCommandOptions>
{
    private readonly IWorld _world;

    public AdvanceCommand(IWorld world)
    {
        _world = world;
    }

    public async Task ExecuteAsync(CommandContext<AdvanceCommandOptions> context)
    {
        var target = string.Equals(context.Arguments.Target, "$self", StringComparison.InvariantCultureIgnoreCase)
            ? context.Player
            : _world.GetPlayer(context.Arguments.Target);

        if (target is null)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
        }
        else
        {
            if (context.Arguments.Level <= 0)
            {
                context.Arguments.Level = 1;
            }

            var before = target.GetPoint(EPoint.LEVEL);
            target.AddPoint(EPoint.LEVEL, context.Arguments.Level);
            GmCommandChange.Note($"{target.Name}: level {before} -> {target.GetPoint(EPoint.LEVEL)}");
            // refused when it would pass the last level: the target is not told he advanced
            if (target.GetPoint(EPoint.LEVEL) == before) context.Player.SendText(Texts.Gm.NotAdvanced, target.Name, before);
            else target.SendText(Texts.Gm.Advanced, target.GetPoint(EPoint.LEVEL));
        }
    }
}

public class AdvanceCommandOptions
{
    [Value(0)] public string Target { get; set; } = "$self";
    [Value(1)] public int Level { get; set; } = 1;
}
