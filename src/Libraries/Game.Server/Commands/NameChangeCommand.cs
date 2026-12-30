using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("name_change", "Mark a character to choose a new name at the character screen")]
public class NameChangeCommand : ICommandHandler<NameChangeCommandOptions>
{
    private readonly IWorld _world;
    private readonly IDbPlayerRepository _players;

    public NameChangeCommand(IWorld world, IDbPlayerRepository players)
    {
        _world = world;
        _players = players;
    }

    public async Task ExecuteAsync(CommandContext<NameChangeCommandOptions> context)
    {
        var name = context.Arguments.Target;
        if (name is null)
        {
            context.Player.SendText(Texts.Gm.NoTarget);
            return;
        }

        if (_world.GetPlayer(name) is PlayerEntity online)
        {
            online.Player.MustChangeName = true;
            online.SavePlayerSnapshot();
            online.SendText(Texts.NameChange.Marked);
        }
        else if (!await _players.MarkNameChangeAsync(name))
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
            return;
        }

        GmCommandChange.Note($"{name}: new name asked");
        context.Player.SendText(Texts.Gm.NameChangeAsked, name);
    }
}

public class NameChangeCommandOptions
{
    [Value(0)] public string? Target { get; set; }
}
