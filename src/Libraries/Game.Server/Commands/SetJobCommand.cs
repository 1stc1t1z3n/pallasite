using CommandLine;
using EnumsNET;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.Game.Commands;

[Command("setjob", "Sets the job (skill group) of current player")]
public class SetJobCommand : ICommandHandler<SetJobCommandOptions>
{
    public Task ExecuteAsync(CommandContext<SetJobCommandOptions> context)
    {
        if (!Enums.TryToObject<ESkillGroup>(context.Arguments.Job, out var job, EnumValidation.IsDefined))
        {
            context.Player.SendText(Texts.Gm.JobInvalid);
            return Task.CompletedTask;
        }

        var before = context.Player.Player.SkillGroup;
        context.Player.Skills.SetSkillGroup(job);
        GmCommandChange.Note($"{context.Player.Name}: skill group {before} -> {context.Player.Player.SkillGroup}");

        return Task.CompletedTask;
    }
}

public class SetJobCommandOptions
{
    [Value(0, Required = true)] public byte Job { get; set; } = 0;
}
