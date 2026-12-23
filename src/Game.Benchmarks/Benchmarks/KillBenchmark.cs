using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// The last hit on a monster: the drops, the death, the experience and the alignment. It is where the server raises most
/// events of the features (ADR-008), with nobody listening. <see cref="Kill"/> has no drops; the other cases have tables of
/// the size of the real ones and a party of four that shares the experience. What they drop is only counted: the cost of
/// an item on the ground (its entity and its timers) is the map's, the same for every drop.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class KillBenchmark : IDisposable
{
    private const uint COMMON = 101, BOSS = 191, METIN = 8005, SPIRIT_STONE = 28030;
    private const int PARTY = 4;

    private TickWorld _world = null!;
    private MonsterEntity _monster = null!;
    private PlayerEntity Player => _world.Players[0];

    private TickWorld _drops = null!;
    private DirectoryInfo _data = null!;
    private PhysicalFileProvider _files = null!;
    private readonly Floor _floor = new();
    private MonsterEntity _common = null!, _boss = null!, _metin = null!;

    private static readonly Action<Entity, bool> SetDead =
        typeof(Entity).GetProperty(nameof(Entity.Dead))!.SetMethod!.CreateDelegate<Action<Entity, bool>>();

    [GlobalSetup]
    public async Task GlobalSetupAsync()
    {
        _world = new TickWorld(mobs: 1, players: 10);
        _monster = _world.Monsters[0];

        _data = Directory.CreateTempSubdirectory("pallasite-kill-drops-");
        WriteTables(_data.FullName);
        var settings = new Dictionary<string, string?>
        {
            ["Game:Drops:MetinStones:0:MonsterProtoId"] = METIN.ToString(CultureInfo.InvariantCulture),
            ["Game:Drops:MetinStones:0:DropChance"] = "60",
        };
        int[] grades = [30, 30, 30, 9, 1];
        for (var i = 0; i < grades.Length; i++) settings[$"Game:Drops:MetinStones:0:RankChance:{i}"] = grades[i].ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < 14; i++) settings[$"Game:Drops:SpiritStones:{i}"] = (SPIRIT_STONE + i).ToString(CultureInfo.InvariantCulture);
        _files = new PhysicalFileProvider(_data.FullName);
        _drops = new TickWorld(mobs: 0, players: PARTY, items: new Protos(), settings: settings,
            data: _files, dice: new Random(144));
        await ((ILoadable)_drops.Get<IDropProvider>()).LoadAsync();

        var party = new PartyData { LeaderId = 1, Members = [.. _drops.Players.Select((p, i) => new PartyMember((uint)(i + 1), p.Name))] };
        for (var i = 0; i < PARTY; i++)
        {
            var member = _drops.Players[i];
            member.Player.Id = (uint)(i + 1);
            member.Player.Level = 40;
            member.SetParty(party);
        }

        var map = _drops.World.GetMapAt(0, 0)!;
        var monsters = _drops.Get<IMonsterManager>();
        _common = Spawn(map, monsters, COMMON, 38, EMonsterLevel.PAWN, EEntityType.MONSTER, 40, 90);
        _boss = Spawn(map, monsters, BOSS, 42, EMonsterLevel.BOSS, EEntityType.MONSTER, 4_000, 9_000);
        _metin = Spawn(map, monsters, METIN, 40, EMonsterLevel.PAWN, EEntityType.STONE, 300, 700);
        _metin.Behaviour = null; // a metin calls its monsters while it is hit; here only the kill counts
        _drops.Tick();

        // S2-68: only who took part shares a kill: each member hits once, the real way. The clock of the world stands still while the
        // measurement goes on (nothing ticks it), so the two minutes of the rule never run out; the check below says so if that changes
        for (var i = 0; i < PARTY; i++) _common.Damage(_drops.Players[i], EDamageType.NORMAL, 1);

        // a setup that drops nothing or shares with nobody still runs and reports a fast, meaningless kill
        var shares = new int[PartyData.MaxMembers];
        if (_boss.KillShares(_drops.Players[0], shares) != PARTY) throw new InvalidOperationException("the party does not share the kill");
        for (var i = 0; i < PARTY; i++) _drops.Players[0].NearBuffer[i] = null;
        for (var i = 0; i < 1000; i++)
        {
            KillCommon();
            KillBoss();
            KillMetin();
        }

        for (var i = 0; i < PARTY; i++)
        {
            if (!_drops.Players[i].IsTakingPart) throw new InvalidOperationException("a member stopped taking part during the setup");
        }

        foreach (var vnum in new uint[] { 1, 10, 40, 50, 80, SPIRIT_STONE })
        {
            if (!_floor.Fell.Contains(vnum)) throw new InvalidOperationException($"item {vnum} never fell: the tables are not read");
        }
    }

    private MonsterEntity Spawn(IMap map, IMonsterManager monsters, uint id, byte level, EMonsterLevel rank, EEntityType type, uint minGold, uint maxGold)
    {
        var proto = new MonsterData
        {
            Id = id, Name = "m" + id, TranslatedName = "m" + id, Type = type, Level = level, Rank = (byte)rank, MinGold = minGold,
            MaxGold = maxGold, Hp = 1000, Experience = 500, DamageRange = [10, 20], Enchantments = new byte[6], Resists = new byte[11],
            DamageMultiply = 1,
        };
        monsters.GetMonster(proto.Id).Returns(proto);
        // the drops go to the floor; the monster is on the real map, with the party around it
        var mob = new MonsterEntity(monsters, _drops.Get<IDropProvider>(), _drops.Get<IAnimationManager>(), _drops.Get<IServiceProvider>(),
            _floor, NullLogger.Instance, proto.Id, 50_000, 50_000);
        map.SpawnEntity(mob);
        return mob;
    }

    /// <summary>
    /// The tables: each monster's own groups, the common drops of every rank and the spirit stones of the metin. Made up, but
    /// as long as those of a real data folder: the common drops are read whole on every kill.
    /// </summary>
    private static void WriteTables(string folder)
    {
        var mob = new System.Text.StringBuilder();
        void Group(string name, string type, uint monster, string head, int first, int count, Func<int, string> chance)
        {
            mob.Append(CultureInfo.InvariantCulture, $"Group\t{name}\n{{\n\tType\t{type}\n\tMob\t{monster}\n{head}");
            for (var i = 0; i < count; i++) mob.Append(CultureInfo.InvariantCulture, $"\t{i + 1}\t{first + i}\t1\t{chance(i)}\n");
            mob.Append("}\n");
        }

        // a common monster: one kill group, one drop group and the drops from level 35
        Group("common_kill", "Kill", COMMON, "\tkill_drop\t8\n", 10, 6, i => $"{100 + i * 50}\t0");
        Group("common_drop", "Drop", COMMON, "", 20, 5, i => $"{0.5 + i:F6}");
        Group("common_limit", "Limit", COMMON, "\tlevel_limit\t35\n", 30, 3, i => $"{0.2 + i * 0.1:F6}");
        // a boss: a kill group, three drop groups (they join) and a level group
        Group("boss_kill", "Kill", BOSS, "\tkill_drop\t1\n", 40, 8, i => $"{50 + i * 25}\t{i * 5}");
        for (var g = 0; g < 3; g++) Group($"boss_drop_{g}", "Drop", BOSS, "", 50 + g * 6, 6, i => $"{2.0 + i * 3:F6}");
        Group("boss_limit", "Limit", BOSS, "\tlevel_limit\t38\n", 70, 4, i => $"{1.0 + i:F6}");
        // a metin: a kill group and a drop group, and its spirit stone from the configuration
        Group("metin_kill", "Kill", METIN, "\tkill_drop\t1\n", 80, 4, i => $"{100 + i * 100}\t0");
        Group("metin_drop", "Drop", METIN, "", 90, 8, i => $"{1.5 + i * 2:F6}");
        File.WriteAllText(Path.Combine(folder, "mob_drop_item.txt"), mob.ToString());

        // 24 lines of four ranks: a level band, a percent, an item, a count
        var common = new System.Text.StringBuilder("PAWN\t\t\t\t\t\tS_PAWN\t\t\t\t\t\tKNIGHT\t\t\t\t\t\tS_KNIGHT\n");
        for (var line = 0; line < 24; line++)
        {
            for (var rank = 0; rank < 4; rank++)
            {
                common.Append(CultureInfo.InvariantCulture,
                    $"{(rank == 0 ? "" : "\t")}r{rank}\t{1 + line % 6 * 15}\t{15 + line % 6 * 15 + 10}\t{0.05 + line * 0.02:F2}\t{100 + line}\t1");
            }

            common.Append('\n');
        }

        File.WriteAllText(Path.Combine(folder, "common_drop_item.txt"), common.ToString());
    }

    [Benchmark]
    public void Kill()
    {
        SetDead(_monster, false); // the map never ticks here, so the body stays
        _monster.Health = 1;
        Player.Player.Experience = 0;
        _monster.Damage(Player, EDamageType.NORMAL, 100);
    }

    [Benchmark]
    public void KillCommon() => KillInParty(_common);

    [Benchmark]
    public void KillBoss() => KillInParty(_boss);

    [Benchmark]
    public void KillMetin() => KillInParty(_metin);

    private void KillInParty(MonsterEntity mob)
    {
        SetDead(mob, false);
        mob.Health = 1;
        for (var i = 0; i < PARTY; i++) _drops.Players[i].Player.Experience = 0;
        mob.Damage(_drops.Players[0], EDamageType.NORMAL, 100);
    }

    public void Dispose()
    {
        _world.Dispose();
        _drops.Dispose();
        _files.Dispose();
        _data.Delete(recursive: true);
    }

    /// <summary>The protos of every item of the tables, from a dictionary: a substitute would allocate on every call</summary>
    private sealed class Protos : IItemManager
    {
        private readonly Dictionary<uint, ItemData> _byId = [];

        public Protos()
        {
            for (uint id = 10; id < 130; id++) _byId[id] = new ItemData { Id = id };
            for (uint grade = 0; grade < 5; grade++)
            for (uint id = SPIRIT_STONE; id < SPIRIT_STONE + 14; id++)
                _byId[id + grade * 100] = new ItemData { Id = id + grade * 100 };
        }

        public ItemData? GetItem(uint id) => _byId.GetValueOrDefault(id);
        public bool TryGetItem(uint id, [NotNullWhen(true)] out ItemData? itemData) => _byId.TryGetValue(id, out itemData);
        public ItemData? GetItemByName(ReadOnlySpan<char> name) => null;
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
        public ItemInstance CreateItem(ItemData proto, byte count = 1) => new() { ItemId = proto.Id, Count = count };
    }

    /// <summary>Where the drops fall: it only notes which items did (the real map would keep every one for five minutes)</summary>
    private sealed class Floor : IMap
    {
        public HashSet<uint> Fell { get; } = [];
        public string Name => "floor";
        public Coordinates Position => default;
        public uint UnitX => 0;
        public uint UnitY => 0;
        public uint Width => 1;
        public uint Height => 1;
        public IWorld World { get; } = Substitute.For<IWorld>();
        public IReadOnlyCollection<IEntity> Entities => [];
        public TownCoordinates? TownCoordinates => null;
        public IEntity? GetEntity(uint vid) => null;
        public void SpawnEntity(IEntity entity) { }
        public void DespawnEntity(IEntity entity) { }
        public bool IsPositionInside(int x, int y) => true;
        public void Update(TickContext ctx) { }

        public void AddGroundItem(ItemInstance item, int x, int y, uint amount = 0, string? ownerName = null, TimeSpan? lifetime = null) =>
            Fell.Add(item.ItemId >= SPIRIT_STONE ? SPIRIT_STONE : item.ItemId);
    }
}
