using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Commands;

[Command("motion", "Play a motion animation on your character")]
public class MotionCommand : ICommandHandler<MotionOptions>
{
    public Task ExecuteAsync(CommandContext<MotionOptions> ctx)
    {
        var player = ctx.Player;
        var packet = new Motion
        {
            Vid = player.Vid,
            VictimVid = 0,
            MotionId = ctx.Arguments.MotionId
        };

        player.Connection.Send(packet);
        player.SendChatCommand($"dance1 {player.Vid} 0");
        foreach (var entity in player.NearbyPlayers.Where(near => !player.IsHiddenFrom(near)))
        {
            entity.Connection.Send(packet);
        }

        return Task.CompletedTask;
    }
}

public class MotionOptions
{
    [Value(0, Required = true)] public ushort MotionId { get; set; }
}
