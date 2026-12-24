using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game;
using Pallasite.Game.Commands;

namespace Pallasite.Features.Arena;

[Command("arena", "The arena: /arena 1 | 2 | leave | yes | no | top | me")]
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
                // in a match: gives it up (it counts as lost, unless the result stands already: then he only leaves); else out of the queue
                player.SendText(arena.GiveUp(id, out var over) ? (over ? ArenaTexts.GaveUpAfterResult : ArenaTexts.GaveUp) : arena.Queue.Leave(id) ? ArenaTexts.Left : ArenaTexts.NotQueued);
                break;
            case "top":
                await arena.TopAsync(id, context.Arguments.Argument == "2" ? 2 : 1, context.Arguments.Range == "2" ? 2 : context.Arguments.Range == "1" ? 1 : 0);
                break;
            case "info":
                await arena.InfoAsync(id, context.Arguments.Argument == "2" ? 2 : 1);
                break;
            case "me":
                await arena.MeAsync(id);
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

    [Value(1)] public string? Argument { get; set; }

    /// <summary>For <c>top</c>: 1 the lower ranking, 2 the upper; none: the one the player is in</summary>
    [Value(2)] public string? Range { get; set; }
}
