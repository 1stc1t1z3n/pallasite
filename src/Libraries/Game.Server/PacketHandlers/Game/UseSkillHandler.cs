using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.Game.World.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;

namespace Pallasite.Game.PacketHandlers.Game;

public class UseSkillHandler : IGamePacketHandler<PlayerUseSkill>
{
    private readonly ILogger<UseSkillHandler> _logger;

    public UseSkillHandler(ILogger<UseSkillHandler> logger)
    {
        _logger = logger;
    }

    public Task ExecuteAsync(GamePacketContext<PlayerUseSkill> ctx, CancellationToken token = default)
    {
        Apply(ctx.Connection, ctx.Packet, _logger);
        return Task.CompletedTask;
    }

    /// <summary>On the tick once it runs (S1-60, see <see cref="TickPacketHandlers"/>), here otherwise</summary>
    internal static void Apply(IGameConnection connection, PlayerUseSkill packet, ILogger logger)
    {
        var player = connection.Player;
        if (player is null || player is PlayerEntity { OwnShop: not null } or PlayerEntity { HoldsRod: true }) return; // a shop is open, or a rod is in the hand: no skills

        if (player is PlayerEntity quizzed && quizzed.RefuseInQuiz()) return;
        if ((player as PlayerEntity)?.RefuseWatching() == true) return;

        if (!Enum.IsDefined((ESkill)(byte)packet.SkillId))
        {
            if (logger.IsEnabled(LogLevel.Debug)) logger.LogDebug("Unknown skill id {SkillId}", packet.SkillId);
            return;
        }

        // the target the client aimed at, on the player's map (none, or not found: no distance to check)
        var target = packet.TargetVid == 0 ? null : PlayerEntity.Known(player.Map?.GetEntity((uint)packet.TargetVid), player);
        if (target is HorseEntity or GroundItem or Lands.BuildingEntity) target = null; // a called horse, a building or a thing on the ground is no target
        player.Skills.UseActiveSkill((ESkill)(byte)packet.SkillId, target);
    }
}
