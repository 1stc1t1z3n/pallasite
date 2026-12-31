using AwesomeAssertions;
using CsCheck;
using Game.Tests.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Extensions;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>
/// F2-02: the bonuses of the worn items (proto applies and the item's own bonuses) in the points, as the original
/// (the original's point changes of worn items, the change of the max HP/SP points and the battle points).
/// Memory only: <see cref="Pallasite.API.IInventory.SetEquipment"/> and RemoveEquipment, the paths the equip
/// handlers and the undo of a refused move (UndoMoves) go through.
/// </summary>
public sealed class EquipmentBonusTests : IAsyncDisposable
{
    private const uint WEAPON = 10;
    private const uint ARMOR = 11010;
    private const uint HELMET = 12010;
    private const uint SHOES = 15010;
    private const uint NECKLACE = 16010;
    private const uint STONE = 28030; // a weapon stone: 5 % penetration, kind 3 (value 5)
    private const uint ARMOUR_STONE = 28130; // a body armour stone: +200 HP

    private static readonly Dictionary<uint, ItemData> Protos = new()
    {
        // Sword: 10-20 damage + 5, and 10 % attack speed
        [WEAPON] = Proto(WEAPON, EItemType.WEAPON, EWearFlags.WEAPON, [0, 0, 0, 10, 20, 5],
            (EApplyType.ATTACK_SPEED, 10)),
        // Body armour: defence 40, +2 per refine level (value 5), and 10 % movement speed
        [ARMOR] = Proto(ARMOR, EItemType.ARMOR, EWearFlags.BODY, [0, 40, 0, 0, 0, 2], (EApplyType.MOV_SPEED, 10)),
        [HELMET] = Proto(HELMET, EItemType.ARMOR, EWearFlags.HEAD, [0, 10, 0, 0, 0, 0], (EApplyType.MAX_HP, 100)),
        [SHOES] = Proto(SHOES, EItemType.ARMOR, EWearFlags.SHOES, [0, 5, 0, 0, 0, 0], (EApplyType.DODGE, 5)),
        [NECKLACE] = Proto(NECKLACE, EItemType.ARMOR, EWearFlags.NECKLACE, [0, 0, 0, 0, 0, 0],
            (EApplyType.MAX_SP, 50), (EApplyType.CRITICAL_PCT, 3)),
        [STONE] = Proto(STONE, EItemType.METIN, EWearFlags.WEAPON, [0, 0, 0, 0, 0, 3], (EApplyType.PENETRATE_PCT, 5)),
        [ARMOUR_STONE] = Proto(ARMOUR_STONE, EItemType.METIN, EWearFlags.BODY, [0, 0, 0, 0, 0, 4],
            (EApplyType.MAX_HP, 200)),
    };

    private readonly ServiceProvider _services;
    private readonly PlayerEntity _player;
    private readonly IItemManager _items = Substitute.For<IItemManager, ILoadable>();

    public EquipmentBonusTests()
    {
        _items.GetItem(Arg.Any<uint>()).Returns(call => Protos.GetValueOrDefault(call.Arg<uint>()));
        _services = new ServiceCollection()
            .AddCoreServices(new ConfigurationBuilder().Build())
            .AddGameServices()
            .AddSingleton(Substitute.For<IServerBase>())
            .AddPallasiteTestLogger()
            .UseInMemoryCache()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder()
                .AddPallasiteDefaults()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "Database:Provider", "sqlite" },
                    { "Database:ConnectionString", "Data Source=equipment_bonus.db" },
                })
                .Build())
            .Replace(new ServiceDescriptor(typeof(IItemManager), _ => _items, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(IFileProvider), _ => Substitute.For<IFileProvider>(),
                ServiceLifetime.Singleton))
            .BuildServiceProvider();

        // MaxHp/MaxSp are the real values (start + draws + HT/IQ), what RecalculateMaxHpSp keeps on the character
        _player = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData
            {
                Id = 1, Name = "Wearer", Level = 10, St = 20, Ht = 10, Dx = 15, Iq = 5, MaxHp = 1000, MaxSp = 200,
                Empire = EEmpire.CHUNJO,
            }, Substitute.For<IGameConnection>());
        // LoadAsync calculates the defence; without the database, wearing and taking off an item does it
        var any = Piece(SHOES);
        Wear(any);
        TakeOff(any);
        _player.Health = 1; // below every max: the clamp on unequip never changes it
        _player.Mana = 1;
    }

    public async ValueTask DisposeAsync()
    {
        _player.Dispose();
        await _services.DisposeDrainedAsync();
    }

    private static ItemData Proto(uint id, EItemType type, EWearFlags wear, int[] values,
        params (EApplyType Type, uint Value)[] applies) => new()
    {
        Id = id, Size = 1, Type = (byte)type, WearFlags = (uint)wear, Values = values,
        Applies = [.. applies.Select(a => new ItemApplyData { Type = (byte)a.Type, Value = a.Value })],
    };

    private static ItemInstance Piece(uint vnum, params (EApplyType Type, short Value)[] bonuses)
    {
        var attributes = new ItemAttribute[ItemInstance.ATTRIBUTE_COUNT];
        for (var i = 0; i < bonuses.Length; i++) attributes[i] = new ItemAttribute((byte)bonuses[i].Type, bonuses[i].Value);
        return new ItemInstance { Id = Guid.NewGuid(), ItemId = vnum, Count = 1, Attributes = attributes };
    }

    private void Wear(ItemInstance item)
    {
        item.Position = (uint)_player.Inventory.EquipmentWindow.GetWearPosition(_items, item.ItemId);
        _player.Inventory.SetEquipment(item, (ushort)item.Position);
    }

    private void TakeOff(ItemInstance item) => _player.Inventory.RemoveEquipment(item);

    [Fact]
    public void WithTheLycanOff_HisBonuses_CountForNothing_AlsoThoseSavedOnAnItem()
    {
        Wear(Piece(HELMET, (EApplyType.ATTACK_BONUS_LYCAN, 10), (EApplyType.RESIST_LYCAN, 10), (EApplyType.RESIST_CLAW, 10),
            (EApplyType.BLEEDING_PCT, 10), (EApplyType.BLEEDING_REDUCE, 10)));

        EApplyType[] his = [EApplyType.ATTACK_BONUS_LYCAN, EApplyType.RESIST_LYCAN, EApplyType.RESIST_CLAW,
            EApplyType.BLEEDING_PCT, EApplyType.BLEEDING_REDUCE];
        his.Select(_player.GetBonus).Should().AllBeEquivalentTo(0);
        _player.GetBonus(EApplyType.MAX_HP).Should().Be(100, "the rest of the piece still counts");
    }

    private uint[] AllPoints() => [.. Enum.GetValues<EPoint>().Select(_player.GetPoint)];

    private uint this[EPoint point] => _player.GetPoint(point);

    /// <summary>
    /// S1-39: the attack grade of each job, from the job's attack stat in the defaults (level 10, ST 20, DX 15, IQ 5):
    /// warrior and sura 20 + 40; ninja 20 + (80 + 30) / 3 = 56; shaman 20 + (80 + 10) / 3 = 50
    /// </summary>
    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_FEMALE, 60u)]
    [InlineData(EPlayerClassGendered.NINJA_MALE, 56u)]
    [InlineData(EPlayerClassGendered.SURA_MALE, 60u)]
    [InlineData(EPlayerClassGendered.SHAMAN_FEMALE, 50u)]
    public void AttackGrade_ByTheJob(EPlayerClassGendered job, uint expected)
    {
        using var player = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData
            {
                Id = 2, Name = "Job", Level = 10, St = 20, Ht = 10, Dx = 15, Iq = 5, PlayerClass = job,
                Empire = EEmpire.CHUNJO,
            }, Substitute.For<IGameConnection>());

        player.GetPoint(EPoint.ATTACK_GRADE).Should().Be(expected);
    }

    /// <summary>
    /// S2-05 (open-mt2 #257): speeds past the original's limits (170 attack, 200 movement for a player) are sent
    /// limited, never wrapped around the byte of the packet. The points packet carries the same speeds the server counts (170 and 200 at most), so a client
    /// paces its swings and its steps by them. The bonuses add as points to 100, as the original: sword +10 and +150 attack speed: 260 added up, 170 counted;
    /// armour +10 and +150 movement: 260 added up, 200 counted. A negative sum is 0.
    /// </summary>
    [Theory]
    [InlineData(150, 150, 170, 200, 170u, 200u)]
    [InlineData(-300, -300, 0, 0, 0u, 0u)] // 110 − 300: below 0
    [InlineData(40, 10, 150, 120, 150u, 120u)] // under the limits: as they are
    public void SpeedsPastTheLimit_PointsCarryTheSpeedsTheServerCounts(short attack, short movement, byte sentAttack,
        byte sentMovement, uint attackPoint, uint movementPoint)
    {
        Wear(Piece(WEAPON, (EApplyType.ATTACK_SPEED, attack)));
        Wear(Piece(ARMOR, (EApplyType.MOV_SPEED, movement)));

        (_player.AttackSpeed, _player.MovementSpeed).Should().Be((sentAttack, sentMovement));
        (this[EPoint.ATTACK_SPEED], this[EPoint.MOVE_SPEED]).Should().Be((attackPoint, movementPoint));
        _player.SendCharacterUpdate();
        _player.Connection.Received(1).Send(Arg.Is<CharacterUpdate>(p =>
            p.AttackSpeed == sentAttack && p.MoveSpeed == sentMovement));
    }

    /// <summary>
    /// A sword with +30 attack, +500 HP and 10 % critical among its bonuses, and a body armour with 10 % HP, +20
    /// defence and 15 % sword resistance. Worked out by hand from the original:
    /// <list type="bullet">
    /// <item>attack grade (a warrior) = 2 × level + 2 × ST + EApplyType.ATT_GRADE_BONUS = 20 + 40 + 30 = 90 (60 without the sword)</item>
    /// <item>MAX_HP = real + min(3500, real × 10 / 100) + 500 = 1000 + 100 + 500 = 1600</item>
    /// <item>DEF_GRADE = level + ⌊0.8 × HT⌋ + armour value1 + 2 × value5 + DEF_GRADE_BONUS = 10 + 8 + 40 + 4 + 20
    /// = 82 (18 without the armour)</item>
    /// <item>speeds: 100 and the bonuses as points: the sword's +10 attack speed is 110; the armour's
    /// +10 movement speed is 110</item>
    /// </list>
    /// </summary>
    [Fact]
    public void SwordAndArmourWithBonuses_PointsAsTheOriginal()
    {
        (this[EPoint.ATTACK_GRADE], this[EPoint.MAX_HP], this[EPoint.DEFENCE_GRADE]).Should().Be((60u, 1000u, 18u));

        Wear(Piece(WEAPON, (EApplyType.ATT_GRADE_BONUS, 30), (EApplyType.MAX_HP, 500), (EApplyType.CRITICAL_PCT, 10)));
        Wear(Piece(ARMOR, (EApplyType.MAX_HP_PCT, 10), (EApplyType.DEF_GRADE_BONUS, 20),
            (EApplyType.RESIST_SWORD, 15)));

        this[EPoint.ATTACK_GRADE].Should().Be(90);
        this[EPoint.MAX_HP].Should().Be(1600);
        this[EPoint.DEFENCE_GRADE].Should().Be(82);
        this[EPoint.CRITICAL_PERCENTAGE].Should().Be(10);
        this[EPoint.RESIST_SWORD].Should().Be(15);
        this[EPoint.ATTACK_SPEED].Should().Be(110);
        this[EPoint.MOVE_SPEED].Should().Be(110);
        (this[EPoint.MIN_WEAPON_DAMAGE], this[EPoint.MAX_WEAPON_DAMAGE]).Should().Be((15u, 25u));
    }

    /// <summary>
    /// Magic attack = 2 × level + 2 × INT + the bonus to it; magic defence = level + (3 × INT + VIT) / 3 + half of the armour part (the value, twice
    /// the upgrade and the defence bonuses) + the bonus to it. A level 10 with INT 5 and VIT 10: 30 and 18; with a sword of +7 magic attack and an
    /// armour of 40, upgrade 2 (so 44), +20 defence and +5 magic defence: 37, and 10 + 25 / 3 + (44 + 20) / 2 + 5 = 55. No damage reads them
    /// </summary>
    [Fact]
    public void MagicAttackAndDefence_AreWorkedOutForTheWindow()
    {
        (this[EPoint.MAGIC_ATTACK_GRADE], this[EPoint.MAGIC_DEFENCE_GRADE]).Should().Be((30u, 18u));

        Wear(Piece(WEAPON, (EApplyType.MAGIC_ATT_GRADE, 7)));
        Wear(Piece(ARMOR, (EApplyType.DEF_GRADE_BONUS, 20), (EApplyType.MAGIC_DEF_GRADE, 5)));

        (this[EPoint.MAGIC_ATTACK_GRADE], this[EPoint.MAGIC_DEFENCE_GRADE]).Should().Be((37u, 55u));
        this[EPoint.ATTACK_GRADE].Should().Be(60, "the physical attack does not move with the magic bonus");
    }

    /// <summary>The percentage of max HP/SP adds at most 3500 HP and 800 SP (as the original)</summary>
    /// <summary>
    /// A bonus point counts as a point of the stat, where the server uses the stat: CON feeds the defence (level + 0.8 HT) and the life per HT of the job
    /// (40 here), INT the spirit per IQ (20) and the IQ point. HT 10 and IQ 5 with +10 each: defence 18 + 8, life 1000 + 400, spirit 200 + 200
    /// </summary>
    [Fact]
    public void ConAndInt_CountAsPointsOfTheStat_InTheDefenceTheLifeAndTheSpirit()
    {
        Wear(Piece(ARMOR, (EApplyType.CON, 10), (EApplyType.INT, 10)));

        (this[EPoint.HT], this[EPoint.IQ]).Should().Be((20u, 15u));
        this[EPoint.DEFENCE_GRADE].Should().Be(18 + 8 + 40 + 4, "the armour's own 44 as well");
        (this[EPoint.MAX_HP], this[EPoint.MAX_SP]).Should().Be((1400u, 400u));

        TakeOffAll();
        (this[EPoint.HT], this[EPoint.IQ], this[EPoint.MAX_HP], this[EPoint.MAX_SP]).Should().Be((10u, 5u, 1000u, 200u));
    }

    /// <summary>A bonus takes the stat up to 255 only (as the other stats), and a negative one takes it down to 0</summary>
    [Theory]
    [InlineData(250, 20, 255u, 5)]
    [InlineData(10, -30, 0u, -10)]
    public void ConBonus_StopsAt255AndAt0(byte own, short bonus, uint point, int lifePoints)
    {
        _player.Player.Ht = own;
        _player.MaxChanged();
        Wear(Piece(ARMOR, (EApplyType.CON, bonus)));

        this[EPoint.HT].Should().Be(point);
        this[EPoint.MAX_HP].Should().Be((uint)(1000 + lifePoints * 40));
    }

    /// <summary>Taking off what gave the maximum cuts the life and the spirit to the lower one, and what is below stays</summary>
    [Fact]
    public void TakingOffConAndInt_CutsTheLifeAndSpiritAboveTheNewMaximum()
    {
        var armour = Piece(ARMOR, (EApplyType.CON, 10), (EApplyType.INT, 10));
        Wear(armour);
        (_player.Health, _player.Mana) = (1400, 400);

        TakeOff(armour);

        (_player.Health, _player.Mana).Should().Be((1000, 200));
    }

    /// <summary>A potion or a skill gives the same bonus as an item, as an affect: the points follow when it comes and when it ends</summary>
    [Fact]
    public void ConAndInt_FromAnAffect_MoveTheMaximumToo()
    {
        _player.AddAffect(9001, EApplyType.CON, 10, 0, 600, 0);
        _player.AddAffect(9002, EApplyType.INT, 10, 0, 600, 0);
        (this[EPoint.MAX_HP], this[EPoint.MAX_SP]).Should().Be((1400u, 400u));
        _player.Connection.Received().Send(Arg.Any<CharacterPoints>());

        _player.RemoveAffects(9001);
        _player.RemoveAffects(9002);
        (this[EPoint.MAX_HP], this[EPoint.MAX_SP]).Should().Be((1000u, 200u));
    }

    /// <summary>The maximum worked out anew from what is worn and affecting now: the stored value, plus the points the CON and INT bonuses move, times the job's life and spirit per point</summary>
    private (uint Hp, uint Sp) Fresh()
    {
        var job = _services.GetRequiredService<IJobManager>().Get(_player.Player.PlayerClass)!;
        var (ht, iq) = (_player.Player.Ht, _player.Player.Iq);
        var con = Math.Clamp(ht + _player.GetBonus(EApplyType.CON), 0, 255) - ht;
        var spirit = Math.Clamp(iq + _player.GetBonus(EApplyType.INT), 0, 255) - iq;
        var hp = _player.Player.MaxHp + _player.GetBonus(EApplyType.MAX_HP) + con * (long)job.HpPerHt;
        var sp = _player.Player.MaxSp + _player.GetBonus(EApplyType.MAX_SP) + spirit * (long)job.SpPerIq;
        return ((uint)hp, (uint)sp);
    }

    private void Same() => ((this[EPoint.MAX_HP], this[EPoint.MAX_SP])).Should().Be(Fresh());

    /// <summary>
    /// The life and spirit the CON and INT bonuses add are kept, not worked out on each read: after every writer (wearing, taking off, an affect added, replaced and
    /// removed, the passives cleared, the own HT and IQ, the class) the kept value is the one worked out anew
    /// </summary>
    [Fact]
    public void TheKeptLifeAndSpiritOfConAndInt_FollowEveryWriter()
    {
        Same();
        var armour = Piece(ARMOR, (EApplyType.CON, 10), (EApplyType.INT, 7));
        Wear(armour);
        Same();
        _player.AddAffect(9001, EApplyType.CON, 5, 0, 600, 0);
        Same();
        _player.AddAffect(9001, EApplyType.CON, 12, 0, 600, 0); // replaces the one of the same kind
        Same();
        _player.AddAffect(9002, EApplyType.INT, -30, 0, 600, 0); // below 0: the stat stops there
        Same();
        _player.Player.Ht = 250; // the points of the level
        _player.MaxChanged();
        Same();
        _player.Player.Iq = 3;
        _player.MaxChanged();
        Same();
        _player.Player.PlayerClass = EPlayerClassGendered.SHAMAN_FEMALE;
        _player.MaxChanged();
        Same();
        _player.ClearPassiveAffects();
        Same();
        _player.RemoveAffects(9001);
        Same();
        TakeOff(armour);
        Same();
        _player.RemoveAffects(9002);
        Same();
    }

    private void TakeOffAll()
    {
        foreach (var slot in Enum.GetValues<EquipmentSlot>())
        {
            if (_player.Inventory.EquipmentWindow.GetItem(slot) is { } item) TakeOff(item);
        }
    }

    [Fact]
    public void MaxHpAndSpPercentage_Capped()
    {
        _player.Player.MaxHp = 40_000;
        _player.MaxChanged();
        _player.Player.MaxSp = 10_000;
        _player.MaxChanged();

        Wear(Piece(ARMOR, (EApplyType.MAX_HP_PCT, 10), (EApplyType.MAX_SP_PCT, 10)));

        this[EPoint.MAX_HP].Should().Be(40_000 + 3500, "10 % of 40000 is 4000, capped at 3500");
        this[EPoint.MAX_SP].Should().Be(10_000 + 800, "10 % of 10000 is 1000, capped at 800");
    }

    /// <summary>
    /// F2-17: the stones in the sockets of a worn weapon or armour count, by the same recalculation.
    /// Sword with the penetration stone and an open socket, armour with the HP stone: penetration 0 + 5 = 5, max HP
    /// 1000 + 200 = 1200. Not a stone (the sword's own vnum in a socket), an open socket and a broken stone count
    /// nothing; neither does a stone in an accessory, whose sockets hold other values.
    /// </summary>
    [Fact]
    public void StonesInTheSockets_CountWhenWorn()
    {
        var sword = Piece(WEAPON);
        sword.Sockets = [(int)STONE, 1, (int)WEAPON];
        var armour = Piece(ARMOR);
        armour.Sockets = [(int)ARMOUR_STONE, 2, 28960];
        var necklace = Piece(NECKLACE);
        necklace.Sockets = [(int)STONE, 0, 0];

        Wear(sword);
        Wear(armour);
        Wear(necklace);

        this[EPoint.PENETRATE_PERCENTAGE].Should().Be(5);
        this[EPoint.MAX_HP].Should().Be(1200);
        TakeOff(sword);
        this[EPoint.PENETRATE_PERCENTAGE].Should().Be(0);
    }

    /// <summary>Taking off an item with max HP leaves HP at most at the new max</summary>
    [Fact]
    public void TakingOffMaxHp_ClampsHp()
    {
        var helmet = Piece(HELMET);
        Wear(helmet);
        _player.Health = this[EPoint.MAX_HP];
        _player.Health.Should().Be(1100);

        TakeOff(helmet);

        _player.Health.Should().Be(1000);
    }

    /// <summary>
    /// The engine recalculates from the worn items, never adds and subtracts: equipping and taking off the five items
    /// any number of times, in any order, gives at each step the points of that set of worn items, and with nothing
    /// worn the base points (all of them, as sent in CharacterPoints).
    /// </summary>
    [Fact]
    public void EquipAndTakeOff_AnyOrder_BackToTheBasePoints()
    {
        var bonusTypes = new[]
        {
            EApplyType.MAX_HP, EApplyType.MAX_HP_PCT, EApplyType.MAX_SP, EApplyType.ATT_GRADE_BONUS,
            EApplyType.DEF_GRADE_BONUS, EApplyType.CRITICAL_PCT, EApplyType.PENETRATE_PCT, EApplyType.ATTACK_SPEED,
            EApplyType.MOV_SPEED, EApplyType.RESIST_FIRE, EApplyType.ATTACK_BONUS_ORC, EApplyType.SKILL,
            EApplyType.STR, EApplyType.DEX, EApplyType.CON, EApplyType.INT,
        };
        var genBonus = Gen.Select(Gen.Int[0, bonusTypes.Length - 1], Gen.Short[0, 50],
            (t, v) => (bonusTypes[t], v));
        var genItems = Gen.Select(genBonus.Array[0, 3], genBonus.Array[0, 3], genBonus.Array[0, 3],
            genBonus.Array[0, 3], genBonus.Array[0, 3],
            (a, b, c, d, e) => new[] { Piece(WEAPON, a), Piece(ARMOR, b), Piece(HELMET, c), Piece(SHOES, d),
                Piece(NECKLACE, e) });
        var genWithStones = Gen.Select(genItems, Gen.Bool, Gen.Bool, (items, sword, armour) =>
        {
            if (sword) items[0].Sockets = [(int)STONE, 1, 0];
            if (armour) items[1].Sockets = [1, (int)ARMOUR_STONE, 0];
            return items;
        });

        // the points that are only the sum of what is worn: a recalculation that does not run (or adds twice) fails
        var summed = new[]
        {
            (EPoint.CRITICAL_PERCENTAGE, EApplyType.CRITICAL_PCT), (EPoint.PENETRATE_PERCENTAGE, EApplyType.PENETRATE_PCT),
            (EPoint.RESIST_FIRE, EApplyType.RESIST_FIRE), (EPoint.ATTACK_BONUS_ORC, EApplyType.ATTACK_BONUS_ORC),
        };
        long Sum(IEnumerable<ItemInstance> worn, EApplyType type) => worn.Sum(item =>
            Protos[item.ItemId].Applies.Concat(item.Sockets.Where(s => s > 0 && Protos.ContainsKey((uint)s))
                    .SelectMany(s => item.ItemId != NECKLACE && Protos[(uint)s].Type == (byte)EItemType.METIN
                        ? Protos[(uint)s].Applies : []))
                .Where(a => a.Type == (byte)type).Sum(a => (long)a.Value) +
            item.Attributes.Where(a => a.Type == (byte)type).Sum(a => (long)a.Value));

        var baseline = AllPoints();
        Gen.Select(genWithStones, Gen.Int[0, 4].Array[1, 40]).Sample((items, toggles) =>
        {
            var worn = new bool[items.Length];
            var pointsBySet = new Dictionary<int, uint[]> { [0] = baseline };
            foreach (var i in toggles)
            {
                if (worn[i]) TakeOff(items[i]);
                else Wear(items[i]);
                worn[i] = !worn[i];

                // the same worn set always gives the same points, whatever came before
                var set = Enumerable.Range(0, items.Length).Where(x => worn[x]).Sum(x => 1 << x);
                var now = AllPoints();
                var wornItems = items.Where((_, x) => worn[x]).ToArray();
                foreach (var (point, type) in summed) this[point].Should().Be((uint)Sum(wornItems, type), "{0}", point);
                if (pointsBySet.TryGetValue(set, out var before)) now.Should().Equal(before);
                else pointsBySet[set] = now;
            }

            for (var i = 0; i < items.Length; i++)
            {
                if (worn[i]) TakeOff(items[i]);
            }

            AllPoints().Should().Equal(baseline);
        }, iter: 200, threads: 1); // one player for all the samples
    }

    /// <summary>
    /// The attack of the character window (points 29 and 30): the grade plus twice the weapon's roll and bonus, the lowest and the highest;
    /// with no weapon, the grade alone. A change of what it depends on sends the points once, with the new values
    /// </summary>
    [Fact]
    public void TheAttackShown_FollowsTheWeaponAndTheAffects_AndIsSentWithThePoints()
    {
        var grade = this[EPoint.ATTACK_GRADE];
        this[EPoint.MIN_ATTACK_DAMAGE].Should().Be(grade).And.Be(this[EPoint.MAX_ATTACK_DAMAGE]);

        Wear(Piece(WEAPON)); // 10 to 20 and a bonus of 5
        this[EPoint.MIN_ATTACK_DAMAGE].Should().Be(grade + 2 * 10 + 2 * 5);
        this[EPoint.MAX_ATTACK_DAMAGE].Should().Be(grade + 2 * 20 + 2 * 5);

        // not fixed numbers only: it is the part of the hit before the victim, at the lowest and the highest roll of the weapon
        this[EPoint.MIN_ATTACK_DAMAGE].Should().Be((uint)_player.AttackBeforeVictim(10, 1));
        this[EPoint.MAX_ATTACK_DAMAGE].Should().Be((uint)_player.AttackBeforeVictim(20, 1));

        var connection = (IGameConnection)_player.Connection;
        connection.ClearReceivedCalls();
        _player.AddAffect(7, EApplyType.ATT_GRADE_BONUS, 30, 0, 600, 0);

        this[EPoint.MIN_ATTACK_DAMAGE].Should().Be(grade + 30 + 2 * 10 + 2 * 5);
        connection.Received(1).Send(Arg.Is<CharacterPoints>(p => p.Points[(int)EPoint.MIN_ATTACK_DAMAGE] == grade + 30 + 30 && p.Points[(int)EPoint.MAX_ATTACK_DAMAGE] == grade + 30 + 50));
    }

    /// <summary>BAL-14: the penetration resistance passive is the same point as the items' resistance, read on normal hits</summary>
    [Fact]
    public void PenetrationResistancePassive_IsThePointTheNormalHitReads()
    {
        this[EPoint.RESIST_PENETRATE].Should().Be(0u);
        _player.AddAffect(0, EApplyType.ANTI_PENETRATE_PCT, 12, 0, -1, 0, isPassive: true);
        this[EPoint.RESIST_PENETRATE].Should().Be(12u);
        Wear(Piece(WEAPON, (EApplyType.ANTI_PENETRATE_PCT, 5)));

        this[EPoint.RESIST_PENETRATE].Should().Be(17u, "the passive and the items add up");
    }

    // ---- the owner's decision (F2-03): no limit on any bonus of the equipment, whoever has the better equipment wins

    [Theory]
    [InlineData(EApplyType.ATTACK_BONUS_HUMAN, EPoint.ATTACK_BONUS_HUMAN, 50u)]
    [InlineData(EApplyType.ATTACK_BONUS_SURA, EPoint.ATTACK_BONUS_SURA, 50u)]
    [InlineData(EApplyType.RESIST_WARRIOR, EPoint.RESIST_WARRIOR, 50u)]
    [InlineData(EApplyType.BLOCK, EPoint.BLOCK, 80u)]
    [InlineData(EApplyType.DODGE, EPoint.DODGE, 80u)]
    public void NoBonusOfTheEquipment_IsLimited_TwoPiecesCountInFull(EApplyType apply, EPoint point, uint expected)
    {
        Wear(Piece(WEAPON, (apply, (short)(expected / 2))));
        Wear(Piece(ARMOR, (apply, (short)(expected / 2))));

        this[point].Should().Be(expected, "the sum counts in full, above 30 % against humans and classes and above 50 % on block and dodge");
    }

    [Fact]
    public void BonusAgainstHumans_ThatAddsPastThirtyPercent_GivesTheFullDamage()
    {
        Wear(Piece(WEAPON, (EApplyType.ATTACK_BONUS_HUMAN, 20)));
        Wear(Piece(ARMOR, (EApplyType.ATTACK_BONUS_HUMAN, 20)));

        _player.CalculateAttackBonus(_player, 1000).Should().Be(1400); // the victim is a player too: the human branch
    }
}
