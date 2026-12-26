using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands.Guild;

/// <summary>The client's guild skill window sends the chat command gskillup with the skill's id when the leader raises a skill; the player never types it</summary>
[Command("gskillup", "Raises a guild skill")]
[CommandNoPermission]
public class GuildSkillUpCommand : ICommandHandler<GuildSkillUpOptions>
{
    public async Task ExecuteAsync(CommandContext<GuildSkillUpOptions> context)
    {
        if (context.Player is PlayerEntity player) await GuildSkillActions.RaiseAsync(player, context.Arguments.SkillId);
    }
}

public class GuildSkillUpOptions
{
    [Value(0, Required = true)] public uint SkillId { get; set; }
}
