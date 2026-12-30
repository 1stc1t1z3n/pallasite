using EnumsNET;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

// The original reads and ignores moves in the login phase: the client can still send some right after a warp
[PacketPhase(EPhase.GAME, IgnoredIn = new[] { EPhase.LOGIN })]
public class CharacterMoveHandler : IGamePacketHandler<CharacterMove>
{
    private readonly ILogger<CharacterMoveHandler> _logger;

    /// <summary>The way the client faces, in degrees: its byte is a fifth of an angle, 0 to 71; a byte above that is brought into 0 to 359 (it also goes out in the spawn of the character)</summary>
    internal static float AngleOf(byte rotation) => rotation % 72 * 5;

    private const byte MASK_SKILL_MOTION = (byte)CharacterMovementType.SKILL_FLAG - 1;

    public CharacterMoveHandler(ILogger<CharacterMoveHandler> logger)
    {
        _logger = logger;
    }

    public Task ExecuteAsync(GamePacketContext<CharacterMove> ctx, CancellationToken token = default)
    {
        Apply(ctx.Connection, ctx.Packet, _logger);
        return Task.CompletedTask;
    }

    /// <summary>
    /// The move itself. On the tick once it runs (S1-60: the connection queues the packet, see
    /// <see cref="Pallasite.Game.World.Entities.PlayerInbox"/>), or here when no tick runs (unit tests).
    /// </summary>
    internal static void Apply(IGameConnection connection, CharacterMove packet, ILogger logger)
    {
        var ctx = (Connection: connection, Packet: packet);
        if (connection.Player is PlayerEntity { OwnShop: not null }) return; // a shop is open: the seller stands still
        if (!ctx.Packet.MovementType.IsDefined() &&
            !ctx.Packet.MovementType.HasAnyFlags(CharacterMovementType.SKILL_FLAG))
        {
            logger.LogError("Received unknown movement type ({MovementType})", ctx.Packet.MovementType);
            TickPacketHandlers.Close(ctx.Connection);
            return;
        }

        if (ctx.Connection.Player is null)
        {
            logger.LogCritical("Cannot move player that does not exist. This is a programmatic failure");
            TickPacketHandlers.Close(ctx.Connection);
            return;
        }

        // S1-05: every movement type reports the client's position; a refused one is neither used nor sent on
        if (ctx.Connection.Player is PlayerEntity mover &&
            !mover.AcceptClientPosition(ctx.Packet.PositionX, ctx.Packet.PositionY))
        {
            return;
        }

        if (logger.IsEnabled(LogLevel.Debug))
        {
            // without the check the call boxes the enum into a new object[] on every move, logged or not
            logger.LogDebug("Received movement packet with type {MovementType}", ctx.Packet.MovementType);
        }

        var loops = ctx.Packet.Argument;
        if (ctx.Connection.Player is PlayerEntity actor)
        {
            // for the natural recovery: a blow of his own is the smallest recovery, a step or a skill motion (the skill's hit makes it an attack) comes next
            if (ctx.Packet.MovementType is CharacterMovementType.ATTACK or CharacterMovementType.COMBO) actor.NoteAttack();
            else actor.NoteAct();
            if (ctx.Packet.MovementType is CharacterMovementType.MOVE or CharacterMovementType.WAIT) actor.NoteStep();
        }

        if (ctx.Packet.MovementType == CharacterMovementType.MOVE)
        {
            ctx.Connection.Player.Goto(ctx.Packet.PositionX, ctx.Packet.PositionY, ctx.Connection.Server.Clock.Now);
        }
        else
        {
            if (ctx.Packet.MovementType is CharacterMovementType.ATTACK or CharacterMovementType.COMBO)
            {
                if (ctx.Packet.MovementType == CharacterMovementType.COMBO) (ctx.Connection.Player as PlayerEntity)?.OpenSwing();
                // todo: cancel mining if actually mining
                // todo: clears some affects (such as invisibility when attacking)
            }
            else if (ctx.Packet.MovementType.HasAnyFlags(CharacterMovementType.SKILL_FLAG))
            {
                var rawMotion = (byte)ctx.Packet.MovementType & MASK_SKILL_MOTION;
                if (ctx.Connection.Player is PlayerEntity caster)
                {
                    var verdict = caster.CheckSkillMotion(rawMotion, ctx.Packet.Argument, out loops);
                    if (verdict == MotionVerdict.Drop) return;
                    if (verdict == MotionVerdict.Refuse)
                    {
                        var count = ++caster.MotionsRefused;
                        if (count == 1 || count % 50 == 0) // a hostile client sends many: the line is the first and every 50th
                            logger.LogWarning("Skill motion {SkillMotion} dropped for {Player} ({Count} so far): not one this player can announce", rawMotion, caster.Name, count);
                        return;
                    }

                    if (verdict == MotionVerdict.Close)
                    {
                        logger.LogError("Skill motion {SkillMotion} is outside what a client sends", rawMotion);
                        TickPacketHandlers.Close(ctx.Connection);
                        return;
                    }
                }

                // todo: cancel mining if actually mining
            }

            // as the original (Move, then Stop): every type but MOVE puts the character where the client stands, so
            // the hit after an ATTACK or COMBO is measured from there (S2-04), not from a walk still under way
            ctx.Connection.Player.Wait(ctx.Packet.PositionX, ctx.Packet.PositionY);
            ctx.Connection.Player.Stop();
        }

        // every movement that was not refused turns the player: an attack or a skill motion on the spot comes with its own angle, and the ambush is judged from where the two stand, not from this angle
        ctx.Connection.Player.Rotation = AngleOf(ctx.Packet.Rotation);

        var movement = new CharacterMoveOut
        {
            MovementType = ctx.Packet.MovementType,
            Argument = loops,
            Rotation = ctx.Packet.Rotation,
            Vid = ctx.Connection.Player.Vid,
            PositionX = ctx.Packet.PositionX,
            PositionY = ctx.Packet.PositionY,
            Time = ctx.Packet.Time,
            Duration = ctx.Packet.MovementType == CharacterMovementType.MOVE
                ? ctx.Connection.Player.MovementDuration
                : 0
        };

        var sender = ctx.Connection.Player;
        var hidden = sender is PlayerEntity { Hidden: true }; // one read of a flag before the loop
        foreach (var entity in sender.NearbyEntities)
        {
            if (entity is PlayerEntity player && (!hidden || !sender.IsHiddenFrom(player)))
            {
                player.Connection.Send(movement);
            }
        }
    }
}
