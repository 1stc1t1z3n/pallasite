using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;

namespace Pallasite.Game.KingdomWar;

/// <summary>The kingdom war (docs/design/combat/kingdom-war.md): the operator's file and its checks here, a war that is on in the other part</summary>
internal sealed partial class KingdomWarService(ILogger<KingdomWarService> logger, IOptions<GameOptions> gameOptions, IFileProvider files,
    IServiceProvider services) : ILoadable
{
    private const string FileName = "kingdom-war.json";
    private const long MostBytes = 1 << 20;

    private KingdomWarOptions Options => gameOptions.Value.KingdomWar;

    /// <summary>Null while the war is off</summary>
    internal KingdomWarFile? File { get; set; }

    public async Task LoadAsync(CancellationToken token = default)
    {
        if (!Options.Enabled) return;
        var info = files.GetFileInfo(FileName);
        if (!info.Exists) throw new FatalLoadException($"Game:KingdomWar is enabled and there is no {FileName} in the data folder");
        if (info.Length > MostBytes) throw new FatalLoadException($"{FileName}: the file is larger than {MostBytes} bytes");
        string text;
        try
        {
            await using var stream = info.CreateReadStream();
            using var reader = new StreamReader(stream);
            text = await reader.ReadToEndAsync(token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new FatalLoadException($"{FileName}: the file cannot be read: {e.Message}");
        }

        if (!KingdomWarFile.TryParse(text, out var file, out var error)) throw new FatalLoadException($"{FileName}: {error}");
        File = file;
        logger.LogInformation("Kingdom war: {File} read", FileName);
    }

    /// <summary>What only the loaded realm can say: the maps and places are there, and the monsters, people and key exist</summary>
    internal void Validate(IWorld world, IMonsterManager monsters, IItemManager items, DungeonManager? dungeons = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(items);
        if (!Options.Enabled || File is not { } file) return;

        Person("npc", file.Npc);
        var key = items.GetItem(file.KeyItem) ?? throw Fault($"keyItem {file.KeyItem} is not in item_proto");
        if (key.Size != 1) throw Fault($"keyItem {file.KeyItem} is larger than one cell");

        foreach (var (name, ground) in file.Grounds)
        {
            var map = MapOf($"{name}.map", ground!.Map!);
            Walkable(map, $"{name}.entry", ground.Entry!.X, ground.Entry.Y);
            if (ground.Monsters is null)
            {
                if (map.SpawnPoints.Count == 0) throw Fault($"{name}: it lists no monsters and {map.Name} has no regen files of its own");
            }
            else
            {
                foreach (var spawn in ground.Monsters!) Monster(map, $"{name}.monsters", spawn!);
            }
            Monster(map, $"{name}.boss", ground.Boss!);
            Person($"{name}.seal.npc", ground.Seal!.Npc);
            Walkable(map, $"{name}.seal", ground.Seal.X, ground.Seal.Y);
        }

        var land = file.HolyLand!;
        var holy = MapOf("holyLand.map", land.Map!);
        if (file.Grounds.Any(g => string.Equals(g.Ground!.Map, holy.Name, StringComparison.OrdinalIgnoreCase)))
            throw Fault($"holyLand.map: {holy.Name} is an access ground too: the Holy Land needs a map of its own");
        foreach (var (kingdom, spot) in new[] { ("shinsoo", land.Start!.Shinsoo!), ("chunjo", land.Start.Chunjo!), ("jinno", land.Start.Jinno!) })
        {
            Walkable(holy, $"holyLand.start.{kingdom}", spot.X, spot.Y);
        }

        foreach (var spawn in land.Monsters!) Monster(holy, "holyLand.monsters", spawn!);
        Monster(holy, "holyLand.boss", land.Boss!);
        return;

        static FatalLoadException Fault(string what) => new($"{FileName}: {what}");

        Map MapOf(string name, string map)
        {
            if (world.GetMapByName(map) is not Map found) throw Fault($"{name}: this server has no map {map}");
            if (!gameOptions.Value.Maps.IsClosed(found.Name)) throw Fault($"{name}: {found.Name} is not in Game:Maps:Closed: players could walk or warp into it");
            if (gameOptions.Value.Empire.Values.Any(town => world.GetMapAt(town.X, town.Y) == found))
                throw Fault($"{name}: {found.Name} is the map a kingdom starts on");
            if (dungeons?.Uses(found.Name) == true) throw Fault($"{name}: {found.Name} is the map of a dungeon");
            return found;
        }

        (int X, int Y) Inside(Map map, string name, int x, int y)
        {
            var at = DungeonManager.Corner(map, x, y);
            return map.IsPositionInside(at.X, at.Y) ? at : throw Fault($"{name} is outside the map {map.Name}");
        }

        void Walkable(Map map, string name, int x, int y)
        {
            var (atX, atY) = Inside(map, name, x, y);
            if (map.IsAttr(new Coordinates((uint)atX, (uint)atY), EMapAttributes.BLOCK | EMapAttributes.OBJECT)) throw Fault($"{name} is on ground that cannot be walked");
        }

        void Monster(Map map, string name, WarSpawn spawn)
        {
            if (monsters.GetMonster(spawn.Monster) is not { Type: EEntityType.MONSTER or EEntityType.STONE })
                throw Fault($"{name} has {spawn.Monster}, which is no monster of mob_proto");
            Walkable(map, name, spawn.X, spawn.Y); // one on blocked ground cannot move, and a boss there may never be reached
        }

        void Person(string name, uint npc)
        {
            if (monsters.GetMonster(npc) is not { Type: EEntityType.NPC }) throw Fault($"{name} is {npc}, which is no NPC of mob_proto");
        }
    }

    /// <summary>The key is made by the war alone: a number that the realm gives or asks for, or that is a dungeon's key, stops the start</summary>
    internal void CheckKeyItem(IReadOnlySet<uint> taken, IEnumerable<uint>? dungeonKeys = null)
    {
        if (Options.Enabled && File is { } war && dungeonKeys?.Contains(war.KeyItem) == true)
            throw new FatalLoadException($"{FileName}: keyItem {war.KeyItem} is a key of a dungeon: the war's key needs a number of its own");
        if (Options.Enabled && File is { } file && taken.Contains(file.KeyItem))
            throw new FatalLoadException($"{FileName}: keyItem {file.KeyItem} is an item that the realm gives or asks for (a drop, a shop, a chest, a recipe, a quest, a prize): the key needs a number of its own");
    }
}
