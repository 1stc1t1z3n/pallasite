using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.World;

/// <summary>
/// The maps that nobody walks into, because a dungeon makes copies of them: no portal opens to one and no NPC takes anybody there. The
/// dungeons register it, whole before the first tick, when the portals enter their maps; without it there is none
/// </summary>
internal interface IOnlyCopied
{
    bool IsOnlyCopied(string mapName);

    /// <summary>Where who is found on such a map goes (a login at a saved position there), as a map and the point of it, in map units (x100 is the world): the exit of the dungeon; null: none</summary>
    (string Map, int X, int Y)? ExitOf(string mapName) => null;

    /// <summary>A player walked into the old portal of such a map: he reads that this dungeon is entered through its guard (who, where). False: nothing was said</summary>
    bool TellDoor(string mapName, PlayerEntity player) => false;

    /// <summary>May who logs in on such a map stay there? An open first floor of a dungeon keeps who still meets its entry</summary>
    bool MayStay(PlayerEntity player, string mapName) => false;
}

/// <summary>
/// Where a portal (CT-09, docs/design/world/portals.md) takes who steps on it. A <c>WARP</c> goes to a point of the world, with the
/// reconnection of every warp; a <c>GOTO</c> to a point of its own map, as a move. Read once, when the portal comes on its map; one whose
/// destination is no good has none and does nothing
/// </summary>
internal sealed partial record Portal(MonsterEntity Stands, EEntityType Kind, int X, int Y, EEmpire Empire, int Radius)
{
    /// <summary>The map that only exists to be copied, when this is the old door to it: it takes nobody, and tells who steps in where the guard is</summary>
    public string? Door { get; init; }

    private const int NameUnit = 100;

    private readonly int _atX = Stands.PositionX, _atY = Stands.PositionY; // it does not walk

    /// <summary>The point is inside its radius</summary>
    public bool Contains(int x, int y)
    {
        long dx = _atX - x, dy = _atY - y;
        return dx * dx + dy * dy <= (long)Radius * Radius;
    }

    /// <summary>
    /// The destination in the internal name of a portal (<see cref="MonsterData.Name"/>, not the translated one): its last two whole
    /// numbers, x and y, in units of 100. What comes before is a label in any encoding, and is not looked at
    /// </summary>
    public static bool TryParse(string? name, out int x, out int y)
    {
        (x, y) = (0, 0);
        var match = Destination().Match(name ?? "");
        return match.Success && IsPoint(match.Groups[1].ValueSpan, out x) && IsPoint(match.Groups[2].ValueSpan, out y);

        static bool IsPoint(ReadOnlySpan<char> digits, out int point) =>
            int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out point) && point <= int.MaxValue / NameUnit &&
            (point *= NameUnit) >= 0;
    }

    [GeneratedRegex(@"(?<![-0-9])([0-9]+)\s+([0-9]+)\s*$")]
    private static partial Regex Destination();

    /// <summary>The portal of <paramref name="entity"/>, which stands on <paramref name="map"/>; null, with a line in the log, when it stays closed</summary>
    public static Portal? Open(MonsterEntity entity, Map map, IServiceProvider services, ILogger logger)
    {
        // ponytail: the level of the row is not a limit (the data has the same one on every WARP): Game:Portals:MinLevel is
        var proto = entity.Proto;
        if (proto.Type is not (EEntityType.WARP or EEntityType.GOTO)) return null;

        string problem;
        if (!TryParse(proto.Name, out var x, out var y))
        {
            problem = "its name does not end in two whole numbers";
        }
        else
        {
            // a WARP counts from the corner of the world, a GOTO from the corner of its map
            long worldX = x, worldY = y;
            if (proto.Type == EEntityType.GOTO) (worldX, worldY) = (worldX + map.Position.X, worldY + map.Position.Y);
            var target = proto.Type == EEntityType.GOTO ? map : map.World.GetMapAt((uint)worldX, (uint)worldY);
            if (worldX > int.MaxValue || worldY > int.MaxValue || target is null || !target.IsPositionInside((int)worldX, (int)worldY))
            {
                problem = $"no map is at its destination {worldX}|{worldY}";
            }
            else if (proto.Type == EEntityType.WARP && services.GetService<IOnlyCopied>()?.IsOnlyCopied(target.Name) == true)
            {
                // closed, and told in the log at the start; but who steps in is told how to come in (one line, when he walks in: Portal.Door)
                logger.LogWarning("The portal {Id} ({Name}) on {Map} at {X}|{Y} is closed: {Problem}", proto.Id, proto.Name, map.Name,
                    entity.PositionX, entity.PositionY, $"{target.Name} only exists to be copied: one comes in by its guard");
                var door = services.GetService<IOptions<GameOptions>>()?.Value.Portals ?? new PortalOptions();
                return new Portal(entity, proto.Type, (int)worldX, (int)worldY, proto.Empire, door.Radius) { Door = target.Name };
            }
            else if (target is Map here && here.IsAttr(new Coordinates((uint)worldX, (uint)worldY), EMapAttributes.BLOCK | EMapAttributes.OBJECT))
            {
                problem = $"its destination {worldX}|{worldY} on {here.Name} is blocked ground";
            }
            else
            {
                // the ground of a map of another process is not known here: the player arrives, as with every warp
                var options = services.GetService<IOptions<GameOptions>>()?.Value.Portals ?? new PortalOptions();
                return new Portal(entity, proto.Type, (int)worldX, (int)worldY, proto.Empire, options.Radius);
            }
        }

        logger.LogWarning("The portal {Id} ({Name}) on {Map} at {X}|{Y} is closed: {Problem}", proto.Id, proto.Name, map.Name,
            entity.PositionX, entity.PositionY, problem);
        return null;
    }
}
