using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.Game.Commands;

[Command("setskillother", "Set a skill level for another player")]
public class SetSkillOtherCommand : ICommandHandler<SetSkillOtherCommandOptions>
{
    public Task ExecuteAsync(CommandContext<SetSkillOtherCommandOptions> context)
    {
        var target = context.Player.Map?.World.GetPlayer(context.Arguments.Target);
        if (target is null)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
            return Task.CompletedTask;
        }

        var before = target.Skills[context.Arguments.SkillId]?.Level;
        target.Skills.SetLevel(context.Arguments.SkillId, context.Arguments.Level);
        target.Skills.Send();
        GmCommandChange.Note($"{target.Name}: skill {context.Arguments.SkillId} {before} -> {target.Skills[context.Arguments.SkillId]?.Level}");

        return Task.CompletedTask;
    }
}

public class SetSkillOtherCommandOptions
{
    [Value(0, Required = true)] public string Target { get; set; } = "";
    [Value(1, Required = true)] public ESkill SkillId { get; set; }
    [Value(2, Required = true)] public ESkillLevel Level { get; set; }
}
