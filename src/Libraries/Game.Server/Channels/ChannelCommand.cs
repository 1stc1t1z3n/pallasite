using CommandLine;
using Pallasite.Game.Commands;
using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Channels;

/// <summary>The channels of the realm and how full they are, or, with a number, the change to that one (docs/design/world/channels.md).
/// Registered only with <c>Game:ChangeChannelInGame</c> and more than one channel: else there is no such command</summary>
[Command("channel", "Shows the channels of the realm, or changes to one: /channel 2")]
[CommandNoPermission]
public sealed class ChannelCommand : ICommandHandler<ChannelCommandOptions>
{
    public Task ExecuteAsync(CommandContext<ChannelCommandOptions> context) =>
        context.Player is PlayerEntity player ? player.AskForChannelAsync(context.Arguments.Number) : Task.CompletedTask;
}

public class ChannelCommandOptions
{
    [Value(0)] public string? Number { get; set; }
}
