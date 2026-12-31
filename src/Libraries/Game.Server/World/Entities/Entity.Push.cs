using System.Buffers.Binary;
using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The push: the server moves an entity along a line, away from a point, and tells the clients with the packet of the
/// knockback (<see cref="SyncPositionOut"/>). The place where it ends is always the server's (docs/design/monsters/monster-skills.md).
/// </summary>
public abstract partial class Entity
{
    private long _pushedTick = -1;
    private ServerTimestamp? _pushedAt;

    /// <summary>
    /// Pushes this entity <paramref name="units"/> away from (<paramref name="fromX"/>, <paramref name="fromY"/>), as far as the
    /// ground allows: it stops before a wall, the edge of the map, a cell without PvP, and in a copy before the entry of the
    /// player's place (never closer to it than it is). Not a player who trades or has a shop open, and at most one push in a tick.
    /// <paramref name="except"/> is not told (his client moved the victim already). With <paramref name="cooldown"/> (and the time of the tick) no push either when the last one was shorter ago than that.
    /// True when it moved. Tick only.
    /// </summary>
    internal bool Push(int fromX, int fromY, int units, PlayerEntity? alsoTell = null, TimeSpan? cooldown = null, ServerTimestamp? now = null,
        PlayerEntity? except = null)
    {
        if (Map is not Map map || units <= 0) return false;
        if (this is PlayerEntity { Invisible: true }) return false;
        if (this is PlayerEntity { Trade: not null } or PlayerEntity { OwnShop: not null } or PlayerEntity { Visiting: not null }) return false;
        if (this is PlayerEntity && IsImmune(ImmuneFall)) return false; // a player with fall immunity stays on his feet (a monster's flag is not read here yet)
        if (_pushedTick == map.Ticks) return false;
        if (cooldown is { } wait && now is { } at && _pushedAt is { } last && map.Clock.ElapsedBetween(last, at) < wait) return false;

        double dx = PositionX - fromX, dy = PositionY - fromY;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1)
        {
            dx = 1;
            dy = 0;
            length = 1;
        }

        // walk outward in the steps the movement check samples a path with: the first point that is a wall, off the
        // map or a cell without PvP ends it (a victim is never thrown across a thin wall or into a safe zone)
        var entry = (this as PlayerEntity)?.CopyPlace is { } place && place.Map == map ? place.Entry : ((int X, int Y)?)null;
        var nearEntry = entry is { } e0 ? Distance(PositionX - e0.X, PositionY - e0.Y) : 0;
        var terrain = (IMovementTerrain)map;
        int x = PositionX, y = PositionY;
        var steps = (int)Math.Ceiling(units / (double)MovementValidator.PathSampleDistance);
        for (var i = 1; i <= steps; i++)
        {
            var reach = Math.Min(i * MovementValidator.PathSampleDistance, units);
            var nextX = PositionX + (int)Math.Round(dx / length * reach);
            var nextY = PositionY + (int)Math.Round(dy / length * reach);
            if (!terrain.IsWalkable(nextX, nextY) || map.IsAttr(new Coordinates((uint)nextX, (uint)nextY), EMapAttributes.NON_PVP) ||
                (this is PlayerEntity && terrain.Closed(x, y, nextX, nextY)))
            {
                break;
            }

            // in a copy, never through the way out: not into the neighbourhood of the entry, nor closer to it once in it
            if (entry is { } door)
            {
                var d = Distance(nextX - door.X, nextY - door.Y);
                if (d < PushKeepFromEntry && d < nearEntry) break;
            }

            (x, y) = (nextX, nextY);
        }

        if (x == PositionX && y == PositionY) return false;

        _pushedTick = map.Ticks;
        _pushedAt = now ?? map.Clock.Now; // a push of a player's skill counts too: the boss's cooldown goes from the last push, whoever made it
        PushAndTell(x, y, alsoTell, except);
        return true;
    }

    /// <summary>The server puts this entity at a place (<see cref="PushTo"/>) and tells the ones who see it, and the entity itself if it is a player, with the packet of the knockback</summary>
    internal void PushAndTell(int x, int y, PlayerEntity? alsoTell = null, PlayerEntity? except = null)
    {
        PushTo(x, y);
        var data = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(data, Vid);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), x);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), y);
        var packet = new SyncPositionOut { Data = data };
        foreach (var viewer in NearbyEntities) // the ones who see it
        {
            if (viewer is PlayerEntity player && player != except && (this is not PlayerEntity moved || moved.IsSeenBy(player))) player.Connection.Send(packet);
        }

        if (this is PlayerEntity thrown && thrown != except) thrown.Connection.Send(packet);
        if (alsoTell is not null && alsoTell != this) alsoTell.Connection.Send(packet);
    }

    /// <summary>How close to the entry of its place a pushed player may end, in a copy (units)</summary>
    internal const int PushKeepFromEntry = 300;

    private static double Distance(int dx, int dy) => Math.Sqrt((double)dx * dx + (double)dy * dy);

    /// <summary>Puts the pushed entity at its new place. A player's movement check goes on from there, without a free budget (<see cref="PlayerEntity.PushTo"/>)</summary>
    internal virtual void PushTo(int x, int y) => Sync(x, y);
}
