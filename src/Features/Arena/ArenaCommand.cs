using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game;
using Pallasite.Game.Commands;

namespace Pallasite.Features.Arena;

[Command("arena", "The arena: /arena 1 | 2 | leave | yes | no")]
[CommandNoPermission]
internal sealed class ArenaCommand(Arena arena) : ICommandHandler<ArenaCommandOptions>
{
    public async Task ExecuteAsync(CommandContext<ArenaCommandOptions> context)
    {
        var (player, id) = (context.Player, context.Player.Player.Id);
        switch (context.Arguments.Action?.ToLowerInvariant())
        {
            case "1":
                await arena.EnterAsync(id, 1);
                break;
            case "2":
                await arena.EnterAsync(id, 2);
                break;
            case "leave":
                // in a match: gives it up (it counts as lost); else out of the queue
                player.SendText(arena.GiveUp(id) ? ArenaTexts.GaveUp : arena.Queue.Leave(id) ? ArenaTexts.Left : ArenaTexts.NotQueued);
                break;
            case "yes" or "no":
                if (!arena.Queue.Answer(id, string.Equals(context.Arguments.Action, "yes", StringComparison.OrdinalIgnoreCase))) player.SendText(ArenaTexts.Nobody);
                break;
            default:
                player.SendText(ArenaTexts.Usage);
                break;
        }
    }
}

internal sealed class ArenaCommandOptions
{
    [Value(0)] public string? Action { get; set; }
}
