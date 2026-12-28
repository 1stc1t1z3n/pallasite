using System.Buffers.Binary;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>
/// S2-08: the client syncs the positions of the characters it pushed (knockback). Checked and sent on to the
/// players around, like the original server.
/// </summary>
public class SyncPositionHandler : IGamePacketHandler<SyncPosition>
{
    private const int ElementSize = 12; // VID (4), x (4), y (4)
    private const int MaxElements = 16;
    private const int HackLimit = 20; // the original's limit of bad syncs
    private const double MaxOwnerDistance = 2500 + 1000; // in hundreds of units, the farthest a synced entity may be from its owner
    private const double MaxSyncDistance = 25; // in hundreds of units
    private const int MaxOwnerTakeDistance = 250; // the farthest a client may take over a sync from
    private static readonly TimeSpan MinSyncInterval = TimeSpan.FromMilliseconds(50); // the original's shortest time between two syncs
    private static readonly TimeSpan OwnerKept = TimeSpan.FromSeconds(3); // how long a client keeps a sync it took

    /// <summary>How long after a hit its knockback may be synced (not in the original, see <see cref="PushedBy"/>)</summary>
    internal static readonly TimeSpan KnockbackWindow = TimeSpan.FromSeconds(1);

    private readonly ILogger<SyncPositionHandler> _logger;
    private readonly PvpManager _pvp;
    private readonly int _maxKnockback, _maxKnockbackMonster;

    public SyncPositionHandler(ILogger<SyncPositionHandler> logger, PvpManager pvp,
        Microsoft.Extensions.Options.IOptions<Pallasite.Game.Extensions.GameOptions> options)
    {
        _logger = logger;
        _pvp = pvp;
        ArgumentNullException.ThrowIfNull(options);
        _maxKnockback = options.Value.Battle.MaxKnockbackUnits;
        _maxKnockbackMonster = options.Value.Battle.MaxKnockbackMonsterUnits;
    }

    public Task ExecuteAsync(GamePacketContext<SyncPosition> ctx, CancellationToken token = default)
    {
        Apply(ctx.Connection, ctx.Packet, _logger, _pvp, _maxKnockback, _maxKnockbackMonster);
        return Task.CompletedTask;
    }

    /// <summary>On the tick once it runs (S1-60, see <see cref="TickPacketHandlers"/>), here otherwise</summary>
    internal static void Apply(IGameConnection connection, SyncPosition packet, ILogger logger, PvpManager pvp, int maxKnockback = 1000, int maxKnockbackMonster = 1300)
    {
        if (connection.Player is not PlayerEntity owner || owner.Map is not { } map || owner.InQuiz || owner.Invisible) return; // nobody is pushed in a quiz hall

        var count = packet.Data.Length / ElementSize;
        if (count > MaxElements)
        {
            logger.LogWarning("Too many SyncPosition elements ({Count}) from {Name}", count, owner.Name);
            count = MaxElements;
        }

        var now = connection.Server.Clock.Elapsed;
        for (var i = 0; i < count; i++)
        {
            var element = packet.Data.AsSpan(i * ElementSize, ElementSize);
            var vid = BinaryPrimitives.ReadUInt32LittleEndian(element);
            var x = BinaryPrimitives.ReadInt32LittleEndian(element[4..]);
            var y = BinaryPrimitives.ReadInt32LittleEndian(element[8..]);

            if (PlayerEntity.Known(map.GetEntity(vid), owner) is not Entity victim) continue;
            // a MonsterEntity's Type is always MONSTER: an NPC, a warp or a goto is told by its proto
            if (victim is MonsterEntity { Proto.Type: EEntityType.NPC or EEntityType.WARP or EEntityType.GOTO }) continue;
            if (!PushedBy(victim, owner, pvp)) continue;
            if (!TakeSync(victim, owner, now)) continue;

            if (Distance100(victim.PositionX - owner.PositionX, victim.PositionY - owner.PositionY) >
                MaxOwnerDistance)
            {
                if (Forgive(owner)) continue;
                Refuse(logger, owner, "too far from the owner", victim, x, y);
                return;
            }

            if (victim.LastSyncAt is { } last && now - last < MinSyncInterval)
            {
                if (Forgive(owner)) continue;
                Refuse(logger, owner, "too often", victim, x, y);
                return;
            }

            if (Distance100(victim.PositionX - x, victim.PositionY - y) > MaxSyncDistance)
            {
                Refuse(logger, owner, "too far", victim, x, y);
                return;
            }

            // the original has no map limit here (it closes or kills on a position without a sectree): skip it
            if (!map.IsPositionInside(x, y)) continue;

            victim.LastSyncAt = now;
            victim.KnockbackPending = false; // one sync for each hit
            Knock(victim, owner, x, y, victim is PlayerEntity ? maxKnockback : maxKnockbackMonster, logger);
        }
    }

    /// <summary>
    /// The end of a knockback is the server's, not the client's claim: from the claim only the direction is taken (the claim must lie roughly
    /// on the line from the attacker through the victim, else that line is the direction), and the server marches the free ground from its own
    /// position of the victim, as far as the claim says but never farther than <paramref name="maxKnockback"/>. Walls, safe zones and the entry
    /// of a copy stop it (<see cref="Entity.Push"/>). The others get the server's end; the attacker too if it is far from what his client drew.
    /// </summary>
    private static void Knock(Entity victim, PlayerEntity owner, int x, int y, int maxKnockback, ILogger logger)
    {
        double cx = x - victim.PositionX, cy = y - victim.PositionY;
        var claimed = Math.Sqrt(cx * cx + cy * cy);
        if (claimed >= 1)
        {
            double lx = victim.PositionX - owner.PositionX, ly = victim.PositionY - owner.PositionY;
            var line = Math.Sqrt(lx * lx + ly * ly);
            var (dx, dy) = (cx / claimed, cy / claimed);
            if (line >= 1 && (lx * dx + ly * dy) / line < OffLineCosine) (dx, dy) = (lx / line, ly / line);
            if (claimed > maxKnockback && logger.IsEnabled(LogLevel.Debug))
                logger.LogDebug("Knockback claim of {Claimed} units cut to {Max} ({Name}, victim {Victim})", (int)claimed, maxKnockback, owner.Name, victim.Vid);
            var units = (int)Math.Min(claimed, maxKnockback);
            victim.Push(victim.PositionX - (int)Math.Round(dx * 1000), victim.PositionY - (int)Math.Round(dy * 1000), units, except: owner);
        }

        // what the attacker's client drew is not what the server did: he is told the real place (a push tells the others)
        double ex = victim.PositionX - x, ey = victim.PositionY - y;
        if (Math.Sqrt(ex * ex + ey * ey) > TellOwnerFrom)
        {
            var data = new byte[ElementSize];
            BinaryPrimitives.WriteUInt32LittleEndian(data, victim.Vid);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), victim.PositionX);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), victim.PositionY);
            owner.Connection.Send(new SyncPositionOut { Data = data });
        }
    }

    /// <summary>The claim's direction must be within 60 degrees of the line attacker to victim</summary>
    private const double OffLineCosine = 0.5;

    /// <summary>The attacker is told the real end when it is farther than this from his claim (units)</summary>
    private const int TellOwnerFrom = 100;

    /// <summary>
    /// Not in the original, which trusts the client here: a knockback comes from a hit, so only a victim the owner hit
    /// in the last <see cref="KnockbackWindow"/>, once for each hit, and a player only while the owner may attack it.
    /// Without it a client that once stood next to anyone could drag them 2500 units every 50 ms (review of #173).
    /// </summary>
    private static bool PushedBy(Entity victim, PlayerEntity owner, PvpManager pvp)
    {
        if (!victim.KnockbackPending || !ReferenceEquals(victim.LastAttacker, owner) ||
            victim.LastHitAt is not { } hit || owner.HitClock - hit > KnockbackWindow)
        {
            return false;
        }

        return victim is not PlayerEntity player || pvp.CanAttack(owner, player);
    }

    /// <summary>As the original: false if another client syncs the victim, or it cannot be moved</summary>
    private static bool TakeSync(Entity victim, PlayerEntity owner, TimeSpan now)
    {
        if (ReferenceEquals(victim, owner)) return false;
        if (victim is MonsterEntity monster && (monster.Proto.AiFlag & EAiFlags.NO_MOVE) != 0) return false;

        var isOwner = victim.SyncOwnerVid == owner.Vid;
        if (!isOwner && victim.SyncOwnerAt is { } since && now - since < OwnerKept) return false;

        var dx = (double)victim.PositionX - owner.PositionX;
        var dy = (double)victim.PositionY - owner.PositionY;
        if (Math.Sqrt(dx * dx + dy * dy) > MaxOwnerTakeDistance)
        {
            return isOwner; // only an owner keeps it from farther
        }

        if (!isOwner)
        {
            victim.SyncOwnerVid = owner.Vid;
            victim.LastSyncAt = null; // a new owner may sync at once
        }

        victim.SyncOwnerAt = now;

        var ownership = new SyncOwnership { OwnerVid = owner.Vid, VictimVid = victim.Vid };
        if (victim is PlayerEntity victimPlayer) victimPlayer.Connection.Send(ownership);
        foreach (var entity in victim.NearbyEntities)
        {
            if (entity is PlayerEntity player && (victim is not PlayerEntity named || named.IsSeenBy(player))) player.Connection.Send(ownership);
        }

        return true;
    }

    private static bool Forgive(PlayerEntity owner)
    {
        if (owner.SyncHackCount >= HackLimit) return false;
        owner.SyncHackCount++;
        return true;
    }

    private static void Refuse(ILogger logger, PlayerEntity owner, string why, Entity victim, int x, int y)
    {
        logger.LogWarning(
            "Closing the connection of {Name}: SyncPosition {Why} ({Victim} at ({VictimX}, {VictimY}), synced to " +
            "({X}, {Y}), owner at ({OwnerX}, {OwnerY}))", owner.Name, why, victim.Vid, victim.PositionX,
            victim.PositionY, x, y, owner.PositionX, owner.PositionY);
        TickPacketHandlers.Close(owner.Connection);
    }

    /// <summary>The exact distance of (dx / 100, dy / 100), as the original: integer hundreds of units</summary>
    private static double Distance100(int dx, int dy)
    {
        double hx = dx / 100, hy = dy / 100;
        return Math.Sqrt(hx * hx + hy * hy);
    }
}
