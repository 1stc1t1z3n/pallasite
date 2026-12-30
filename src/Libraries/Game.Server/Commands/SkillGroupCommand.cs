using CommandLine;
using EnumsNET;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("skillgroup", "Choose your skill path (1 or 2). One-time choice at level 5+.")]
[CommandNoPermission]
public class SkillGroupCommand : ICommandHandler<SkillGroupCommandOptions>
{
    public Task ExecuteAsync(CommandContext<SkillGroupCommandOptions> context)
    {
        var player = context.Player;

        if (player.GetPoint(EPoint.LEVEL) < PlayerSkills.MINIMUM_LEVEL)
        {
            player.SendText(Texts.Commands.SkillGroupLevel, PlayerSkills.MINIMUM_LEVEL);
            return Task.CompletedTask;
        }

        if ((byte)player.Player.SkillGroup != 0)
        {
            player.SendText(Texts.Commands.SkillGroupChosen);
            return Task.CompletedTask;
        }

        if (player is not PlayerEntity { } self || !self.MaySetSkillPath())
        {
            player.SendText(Texts.Commands.SkillGroupNotOffered);
            return Task.CompletedTask;
        }

        if (!Enums.TryToObject<ESkillGroup>(context.Arguments.Group, out var group, EnumValidation.IsDefined))
        {
            player.SendText(Texts.Commands.SkillGroupUsage);
            return Task.CompletedTask;
        }

        player.Skills.SetSkillGroup(group);
        if (player.Player.SkillGroup != group) // a path his class does not have (the Lycan has one)
        {
            player.SendText(Texts.Commands.SkillGroupNotOffered);
            return Task.CompletedTask;
        }

        self.ForgetSkillPathOffer();
        player.SendText(Texts.Commands.SkillGroupDone);

        return Task.CompletedTask;
    }
}

public class SkillGroupCommandOptions
{
    [Value(0, Required = true)] public byte Group { get; set; } = 0;
}
