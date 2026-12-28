using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.Game.Commands;

[Command("setskill", "Set a skill level for yourself")]
public class SetSkillCommand : ICommandHandler<SetSkillCommandOptions>
{
    public Task ExecuteAsync(CommandContext<SetSkillCommandOptions> context)
    {
        var before = context.Player.Skills[context.Arguments.SkillId]?.Level;
        context.Player.Skills.SetLevel(context.Arguments.SkillId, context.Arguments.Level);
        context.Player.Skills.Send();
        GmCommandChange.Note($"{context.Player.Name}: skill {context.Arguments.SkillId} {before} -> {context.Player.Skills[context.Arguments.SkillId]?.Level}");

        return Task.CompletedTask;
    }
}

public class SetSkillCommandOptions
{
    [Value(1, Required = true)] public ESkill SkillId { get; set; }
    [Value(2, Required = true)] public ESkillLevel Level { get; set; }
}
