using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Game.GuildWars;

namespace Pallasite.Game.Commands;

/// <summary>
/// The guild window's war buttons: <c>/war name type</c> declares a war (the declare window), <c>/war name</c> is the
/// accept button of the question a declaration opens
/// </summary>
[Command("war", "Declares a guild war or accepts one: /war guild [type]")]
[CommandNoPermission]
internal sealed class WarCommand(GuildWarManager wars) : ICommandHandler<WarOptions>
{
    public Task ExecuteAsync(CommandContext<WarOptions> context)
    {
        var (player, options) = (context.Player, context.Arguments);
        if (options.Type is null && wars.HasDeclarationFor(player, options.Guild)) return wars.AcceptAsync(player, options.Guild);
        return wars.DeclareAsync(player, options.Guild, options.Type ?? 0);
    }
}

public class WarOptions
{
    [Value(0, Required = true)] public string Guild { get; set; } = "";
    [Value(1, Required = false)] public int? Type { get; set; }
}

/// <summary>One who watches a war goes back to where he asked</summary>
[Command("war_leave", "Stops watching a guild war")]
[CommandNoPermission]
internal sealed class WarLeaveCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is PlayerEntity { WarWatching: true } watcher) watcher.LeaveToExit();
        return Task.CompletedTask;
    }
}

/// <summary>A second name of <c>/war_leave</c>: the client's own exit button sends it</summary>
[Command("observer_exit", "Stops watching a guild war")]
[CommandNoPermission]
internal sealed class ObserverExitCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context) => new WarLeaveCommand().ExecuteAsync(context);
}

/// <summary>The decline button of the question: <c>/nowar name</c></summary>
[Command("nowar", "Refuses a guild war: /nowar guild")]
[CommandNoPermission]
internal sealed class NoWarCommand(GuildWarManager wars) : ICommandHandler<NoWarOptions>
{
    public Task ExecuteAsync(CommandContext<NoWarOptions> context) => wars.RefuseAsync(context.Player, context.Arguments.Guild);
}

public class NoWarOptions
{
    [Value(0, Required = true)] public string Guild { get; set; } = "";
}
