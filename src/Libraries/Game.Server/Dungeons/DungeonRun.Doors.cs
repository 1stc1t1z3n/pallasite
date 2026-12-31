using System.Globalization;
using Microsoft.Extensions.Logging;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>One-way doors (docs/design/dungeons/catacomb-pieces.md, M6): who steps on one is at its other end, in the same copy</summary>
internal sealed partial class DungeonRun
{
    /// <summary>How near a door takes him (units)</summary>
    internal const int DoorReach = 300;

    private readonly HashSet<uint> _arrived = []; // no door takes him until he has stepped off every door
    private readonly List<string> _layouts = []; // what was drawn, for the log at the end

    /// <summary>Which end of every door the phase that runs uses</summary>
    internal int DoorLayout { get; private set; }

    private void BeginDoors(DungeonPhase phase)
    {
        _arrived.Clear();
        if (phase.Doors is not { Count: > 0 } doors) return;
#pragma warning disable CA5394 // a game draw, not a secret key
        DoorLayout = dice.Next(doors[0].To.Count);
#pragma warning restore CA5394
        _layouts.Add(string.Create(CultureInfo.InvariantCulture, $"{Phase}:{DoorLayout}"));
    }

    private void StepDoors()
    {
        if (Phase < 0 || File.PhaseList[Phase].Doors is not { Count: > 0 } doors || Copy.Closing) return;
        for (var i = 0; i < _members.Count; i++)
        {
            var id = _members[i];
            if (PlayerOf(id) is not { LeftTheGame: false, WarpTo: null, Dead: false } player || player.SpawnedOn != Copy) continue;
            PhaseDoor? on = null;
            for (var d = 0; d < doors.Count && on is null; d++)
            {
                if (Near(player, doors[d].X, doors[d].Y)) on = doors[d];
            }

            if (on is null)
            {
                _arrived.Remove(id);
                continue;
            }

            var (x, y) = DungeonManager.Corner(Copy, on.To[DoorLayout].X, on.To[DoorLayout].Y);
            // a gate holds a door as it holds a walk
            if (_arrived.Contains(id) || Closed(player.PositionX, player.PositionY, x, y)) continue;
            _arrived.Add(id);
            player.ThroughADoor(x, y);
        }
    }

    private bool Near(PlayerEntity player, int atX, int atY)
    {
        var (x, y) = DungeonManager.Corner(Copy, atX, atY);
        long dx = player.PositionX - x, dy = player.PositionY - y;
        return dx * dx + dy * dy <= (long)DoorReach * DoorReach;
    }

    private void LogDoors()
    {
        if (_layouts.Count > 0 && Log is { } log && log.IsEnabled(LogLevel.Information))
            log.LogInformation("Dungeon {Id}: copy {Number} had the doors (phase:layout) {Layouts}", File.Id, Copy.Number, string.Join(' ', _layouts));
    }
}
