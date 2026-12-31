using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Packets;
using Pallasite.API.Packets.QuickBar;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>Key items and seals (docs/design/dungeons/dungeon-pieces.md, P2 and tests 4 to 11d and 33)</summary>
public sealed partial class DungeonPhaseTests
{
    private const uint Seal = 50;

    /// <summary>The items 1 to 4, of one cell: the keys of the tests</summary>
    private static IItemManager Protos()
    {
        var items = Substitute.For<IItemManager, ILoadable>();
        foreach (var id in new uint[] { 1, 2, 3, 4 })
        {
            items.GetItem(id).Returns(new ItemData { Id = id, Name = "Key", TranslatedName = "Key", Size = 1 });
        }

        return items;
    }

    private const string OneKey = """{ "item": 1, "from": [42], "everyKills": [1, 1] }""";
    private const string Seals = """{ "used": { "item": 1, "on": 50 } }""";

    /// <summary>A phase of 40 monsters that come by waves and can always die, with two seals a pace from the point (500, 500)</summary>
    private (DungeonRun Run, Map Copy, PlayerEntity Player) KeyFloor(string keys = OneKey, string until = Seals, string rest = "", int monsters = 40,
        bool seals = true)
    {
        _tick.Get<IMonsterManager>().GetMonster(Seal).Returns(new MonsterData
        {
            Id = Seal, Name = "seal", TranslatedName = "Seal", Type = EEntityType.NPC, Hp = 1, Enchantments = new byte[6], Resists = new byte[11]
        });
        var objects = seals ? $"\"objects\": [ {{ \"npc\": {Seal}, \"x\": 503, \"y\": 500 }}, {{ \"npc\": {Seal}, \"x\": 506, \"y\": 500 }} ]," : "";
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 3600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(monsters, 520, 520)}} ],
                          "waves": { "spawn": [ {{Spawn(1, 520, 520)}} ], "everySeconds": 600, "maxAlive": 60 },
                          "keys": [ {{keys}} ], {{objects}} {{rest}} "until": {{until}} } ]
            """));
        var player = Player(copy);
        Step(run);
        MoveTo(player, copy, 500, 500);
        return (run, copy, player);
    }

    private static List<GroundItem> Down(Map copy) => copy.Entities.OfType<GroundItem>().Where(g => !g.Gone).ToList();

    private static List<ItemInstance> Keys(PlayerEntity player) => player.Inventory.Items.Where(i => i.IsKey).ToList();

    private static List<MonsterEntity> SealsOf(Map copy) => copy.Entities.OfType<MonsterEntity>().Where(m => m.Proto.Id == Seal).ToList();

    private void Pick(PlayerEntity player, Map copy, GroundItem down)
    {
        player.Move(down.PositionX, down.PositionY);
        _tick.Tick();
        player.PickupAsync(down).IsCompletedSuccessfully.Should().BeTrue("a key is picked up in one step of the tick");
        _tick.Tick();
    }

    /// <summary>Kills until a key falls, and picks it up</summary>
    private ItemInstance Get(DungeonRun run, Map copy, PlayerEntity player)
    {
        var before = Keys(player);
        Kill(run, 1);
        _tick.Tick();
        Pick(player, copy, Down(copy)[^1]);
        return Keys(player).Except(before).Single();
    }

    private void Give(PlayerEntity player, Map copy, ItemInstance key, MonsterEntity seal, byte count = 1, WindowType window = WindowType.INVENTORY)
    {
        MoveTo(player, copy, 503, 500);
        var handler = new ItemGiveHandler(NullLogger<ItemGiveHandler>.Instance, _tick.Get<GameEventManager>());
        handler.ExecuteAsync(new GamePacketContext<ItemGive>(
            new ItemGive { TargetVid = seal.Vid, Window = window, Position = (ushort)key.Position, Count = count }, (Pallasite.API.IGameConnection)player.Connection), TestContext.Current.CancellationToken)
            .IsCompletedSuccessfully.Should().BeTrue();
        _tick.Tick();
    }

    private static void Use(PlayerEntity player, ItemInstance key) => player.KeyRunOf(key)!.UseKey(player, key);

    [Fact]
    public void BothDeathsOfAResurrectionCountForKeys_AndADeathThatIsNoKillDoesNot()
    {
        var (run, copy, player) = KeyFloor(seals: false, until: """{ "kills": [1000, 1000] }""");
        var first = run.AliveMonsters.First();
        first.Proto.ResurrectionId = 42;
        var before = run.AliveMonsters.ToList();
        first.Damage(player, Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, 1_000_000);
        _tick.Tick();
        first.Proto.ResurrectionId = 0;
        var next = run.AliveMonsters.Except(before).Should().ContainSingle().Which;
        next.Damage(player, Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, 1_000_000);
        var revived = run.AliveMonsters.First();
        revived.NoKill = true;
        revived.Die();
        _tick.Tick();

        Down(copy).Should().HaveCount(2);
        run.Kills.Should().Be(2);
    }

    [Fact]
    public void AKeyFallsAtTheKillDrawn_AndNotBefore_WhateverTheMonsterCarries()
    {
        var (run, copy, _) = KeyFloor("""{ "item": 1, "from": [42], "everyKills": [15, 15] }""");
        foreach (var monster in run.AliveMonsters) monster.NoLoot = true;
        Kill(run, 14);
        _tick.Tick();
        Down(copy).Should().BeEmpty();
        Kill(run, 1);
        _tick.Tick();
        Down(copy).Should().ContainSingle().Which.Item.ItemId.Should().Be(1);
    }

    [Fact]
    public void TwentyKeysLieAtMost_APickUpMakesNoneFall_TheNextKillDoes()
    {
        var (run, copy, player) = KeyFloor(monsters: 59);
        Kill(run, 25);
        _tick.Tick();
        Down(copy).Should().HaveCount(20);
        Pick(player, copy, Down(copy)[0]);
        Down(copy).Should().HaveCount(19);
        Kill(run, 1);
        _tick.Tick();
        Down(copy).Should().HaveCount(20);
    }

    [Fact]
    public void ABagHoldsAtMostMostInBagOfOneKey_AFullBagLeavesItOnTheGround_AndKeysNeverStack()
    {
        var (run, copy, player) = KeyFloor(rest: "\"mostInBag\": 2,");
        Get(run, copy, player);
        Get(run, copy, player);
        Kill(run, 1);
        _tick.Tick();
        Pick(player, copy, Down(copy)[0]);
        (Keys(player).Count, Down(copy).Count).Should().Be((2, 1));
        Keys(player).Select(k => k.Position).Should().OnlyHaveUniqueItems();
        Inventory.SameKind(Keys(player)[0], Keys(player)[1]).Should().BeFalse();

        var (other, second, full) = KeyFloor();
        while (full.Bag.TryPlaceFirstFree(new ItemInstance { ItemId = 4, Count = 1 })) { }

        Kill(other, 1);
        _tick.Tick();
        Pick(full, second, Down(second)[0]);
        (Keys(full).Count, Down(second).Count).Should().Be((0, 1));
    }

    [Fact]
    public void WithAMoveOfTheBagUnderWay_NoKeyIsPickedUp()
    {
        var (run, copy, player) = KeyFloor();
        var moving = new ItemInstance { ItemId = 4, Count = 1 };
        player.Bag.TryPlaceFirstFree(moving).Should().BeTrue();
        Kill(run, 1);
        _tick.Tick();

        player.Bag.Mark(moving); // a write of it is in flight: an undo would put it back in its old cell
        Pick(player, copy, Down(copy)[0]);
        (Keys(player).Count, Down(copy).Count).Should().Be((0, 1));
        (Heard(player, Texts.Refusal.Pending.Format(Language.Pt)) + Heard(player, Texts.Refusal.Pending.Format(Language.En))).Should().Be(1, "he reads why");

        player.Bag.Unmark(moving);
        Pick(player, copy, Down(copy)[0]);
        Keys(player).Should().ContainSingle();
    }

    [Fact]
    public void AKeyOnTheShortcutBar_TakesItsShortcutWithItWhenItEnds()
    {
        var (run, copy, player) = KeyFloor();
        var key = Get(run, copy, player);
        player.QuickSlotBar.Add(2, new QuickSlotData { Type = QuickSlotBar.ItemType, Position = (byte)key.Position });
        var sent = ((FakeConnection)player.Connection).Packets!;

        run.GetType().GetMethod("EndKeys", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(run, null);

        Keys(player).Should().BeEmpty();
        sent.OfType<QuickBarRemoveOut>().Should().ContainSingle().Which.Position.Should().Be(2);
    }

    [Fact]
    public void ADeadHolderWhoLogsOut_DropsTheKeys_AndTakesNoneWithHim()
    {
        var (run, copy, player) = KeyFloor();
        var key = Get(run, copy, player);
        player.Die();
        Keys(player).Should().ContainSingle("a death alone does not take them");

        _ = _tick.World.DespawnPlayerAsync(player);
        _tick.Tick();

        Keys(player).Should().BeEmpty();
        _tick.World.KeyHolders.Should().BeEmpty();
        _tick.Tick();
        Down(copy).Should().ContainSingle(g => g.Item == key);
    }

    // the ways out that warp (the guard, a restart in town, staff) are one hook in Warp: the E2E goes through it
    [Fact]
    public void ALostConnection_DropsTheKeysWhereHeStood_BeforeTheSave()
    {
        var (run, copy, player) = KeyFloor();
        var key = Get(run, copy, player);
        var (x, y) = (player.PositionX, player.PositionY);

        _ = _tick.World.DespawnPlayerAsync(player);
        _tick.Tick();

        Keys(player).Should().BeEmpty();
        _tick.World.KeyHolders.Should().BeEmpty();
        _tick.Tick();
        var down = Down(copy).Single(g => g.Item == key);
        (down.PositionX, down.PositionY).Should().Be((x, y));
    }

    [Fact]
    public async Task AKeyIsHeld_AndNeverARow_AlsoWithoutItsMark()
    {
        var (run, copy, player) = KeyFloor();
        using (var scope = _tick.Get<IServiceProvider>().CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.Players.Add(new Pallasite.Game.Persistence.Entities.Player
            {
                Id = player.Player.Id, AccountId = Guid.NewGuid(), Name = player.Name, Empire = player.Empire, CreatedAt = default, UpdatedAt = default,
                PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 1, Experience = 0, Gold = 0, St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = 0,
                PositionY = 0, Health = 1, Mana = 1, Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0, AvailableStatusPoints = 0,
                AvailableSkillPoints = 0
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var key = Get(run, copy, player);
        ItemInstance[] others = [new() { PlayerId = player.Player.Id, ItemId = 4, Count = 1 }, new() { PlayerId = player.Player.Id, ItemId = 4, Count = 1, Position = 1 }];
        var cell = key.Position;
        await new ItemMoveHandler(NullLogger<ItemMoveHandler>.Instance).ExecuteAsync(new GamePacketContext<ItemMove>(
            new ItemMove { FromWindow = WindowType.INVENTORY, FromPosition = (ushort)cell, ToWindow = WindowType.INVENTORY, ToPosition = (ushort)(cell + 3), Count = 1 },
            (Pallasite.API.IGameConnection)player.Connection), TestContext.Current.CancellationToken);
        key.Position.Should().Be(cell, "a key stays in its cell");
        var queue = _tick.Get<WriteBehindQueue>();
        foreach (var marked in new[] { true, false })
        {
            key.IsKey = marked;
            player.IsHeld(key).Should().BeTrue();
            (await player.DestroyItemAsync(key)).Should().BeFalse();
            using var unit = player.BeginWriteUnit();
            player.QueueItem(others[0]);
            player.QueueItem(key);
            player.QueueItem(others[1]);
            if (marked)
            {
                queue.SaveItem(key, null);
                player.QueueItemDelete(key);
            }

            await unit.CommitAsync();
        }

        await queue.FlushAsync();
        using var check = _tick.Get<IServiceProvider>().CreateScope();
        var rows = await check.ServiceProvider.GetRequiredService<GameDbContext>().Items.Select(i => i.Id).ToListAsync(TestContext.Current.CancellationToken);
        rows.Should().BeEquivalentTo(others.Select(o => o.Id), "the two are written and the key is not");
    }

    [Theory]
    [InlineData("close", false)]
    [InlineData("close", true)]
    [InlineData("win", false)]
    [InlineData("phase clock", false)]
    public void WhenTheCopyOrThePhaseEnds_NoKeyIsLeft_InABagOrOnTheGround(string end, bool dead)
    {
        var (run, copy, player) = KeyFloor(rest: end == "phase clock" ? "\"limitSeconds\": 60," : "");
        var first = Get(run, copy, player);
        var second = Get(run, copy, player);
        Kill(run, 1);
        _tick.Tick();
        if (dead) player.Die();

        if (end == "close") copy.Closing = true;
        else if (end == "phase clock")
        {
            Give(player, copy, first, SealsOf(copy)[0]); // one seal of two is closed
            Step(run, 61_000);
        }
        else
        {
            Give(player, copy, first, SealsOf(copy)[0]);
            Give(player, copy, second, SealsOf(copy)[0]);
            Step(run);
            run.Now.Should().Be(DungeonRun.Stage.Won, "every seal has its key");
        }

        _tick.Tick();
        _tick.Tick();
        if (end == "phase clock") copy.Closing.Should().BeTrue("the run is lost");
        Keys(player).Should().BeEmpty();
        _tick.World.KeyHolders.Should().BeEmpty();
        if (end != "close") Down(copy).Should().BeEmpty();
    }

    [Fact]
    public void OneSealTakesOneKey_AndNothingElseChangesAnything()
    {
        var (run, copy, a) = KeyFloor();
        var b = Player(copy);
        Step(run);
        var key = Get(run, copy, a);
        var spare = Get(run, copy, b);
        var seals = SealsOf(copy);
        var (other, second, c) = KeyFloor();
        var foreign = Get(other, second, c);

        Give(a, copy, key, seals[0], count: 2);
        Give(a, copy, key, seals[0], window: WindowType.EQUIPMENT);
        Give(a, copy, key, SealsOf(second)[0]);
        Give(c, second, foreign, seals[0]);
        MoveTo(a, copy, 600, 600);
        new ItemGiveHandler(NullLogger<ItemGiveHandler>.Instance, _tick.Get<GameEventManager>()).ExecuteAsync(new GamePacketContext<ItemGive>(
            new ItemGive { TargetVid = seals[0].Vid, Window = WindowType.INVENTORY, Position = (ushort)key.Position, Count = 1 },
            (Pallasite.API.IGameConnection)a.Connection), TestContext.Current.CancellationToken).IsCompletedSuccessfully.Should().BeTrue(); // from too far
        SealsOf(copy).Should().HaveCount(2);
        Keys(a).Should().ContainSingle();

        Give(a, copy, key, seals[0]);
        Give(b, copy, spare, seals[0]); // the same seal, a tick later
        Give(a, copy, key, seals[1]); // the same key again
        SealsOf(copy).Should().ContainSingle();
        (Keys(a).Count, Keys(b).Count).Should().Be((0, 1));
    }

    [Fact]
    public void AFalseKeyIsLost_AndAKeyThatASealDoesNotAskForIsNotTaken()
    {
        var (run, copy, player) = KeyFloor("""
            { "item": 2, "from": [42], "everyKills": [1, 1], "false": true }, { "item": 3, "from": [42], "everyKills": [2, 2] },
            { "item": 1, "from": [42], "everyKills": [500, 500] }
            """);
        Kill(run, 2);
        _tick.Tick();
        foreach (var down in Down(copy)) Pick(player, copy, down);
        var wrong = Keys(player).Single(k => k.ItemId == 3);
        var lie = Keys(player).First(k => k.ItemId == 2);
        var held = Keys(player).Count;
        Give(player, copy, wrong, SealsOf(copy)[0]);
        Keys(player).Should().Contain(wrong);
        Give(player, copy, lie, SealsOf(copy)[0]);
        Keys(player).Should().HaveCount(held - 1).And.NotContain(lie);
        SealsOf(copy).Should().HaveCount(2, "no seal closed");
    }

    [Fact]
    public void AKeyDroppedByHandLiesForAnother_AndAChestGivesItsMapAtTheOneDrawn()
    {
        var (run, copy, player) = KeyFloor(
            """{ "item": 2, "from": [42], "everyKills": [1, 1], "opensInto": 3, "everyOpened": [3, 3] }""",
            """{ "used": { "item": 3 } }""", seals: false);
        var chest = Get(run, copy, player);
        player.DropItemAsync(chest, 2).IsCompletedSuccessfully.Should().BeTrue();
        Keys(player).Should().ContainSingle("a count of 2 drops nothing");
        player.DropItemAsync(chest, 1).IsCompletedSuccessfully.Should().BeTrue();
        _tick.Tick();
        Pick(player, copy, Down(copy).Single());

        Use(player, chest);
        Use(player, Get(run, copy, player));
        Keys(player).Should().BeEmpty("two of three are empty");
        var third = Get(run, copy, player);
        Use(player, third);
        third.ItemId.Should().Be(3);
        Keys(player).Should().ContainSingle().Which.Should().BeSameAs(third);
        Use(player, third);
        Step(run);
        run.Now.Should().Be(DungeonRun.Stage.Won);
    }

    [Fact]
    public void EveryKeyIsInOnePlace_ThroughHundredThousandSteps()
    {
        var (run, copy, a) = KeyFloor(monsters: 59);
        var b = Player(copy);
        Step(run);
#pragma warning disable CA5394 // fixed seed, a test
        var random = new Random(7);
        var seen = new HashSet<ItemInstance>(ReferenceEqualityComparer.Instance);
        for (var step = 0; step < 100_000; step++)
        {
            var player = random.Next(2) == 0 ? a : b;
            var down = run.KeysDown;
            switch (random.Next(5))
            {
                case 0 when down.Count > 0:
                    var target = down[random.Next(down.Count)];
                    if (!target.Gone) player.Move(target.PositionX, target.PositionY);
                    if (!target.Gone) player.PickupAsync(target).IsCompletedSuccessfully.Should().BeTrue();
                    break;
                case 1 when Keys(player) is [var first, ..]:
                    player.DropItemAsync(first, 1).IsCompletedSuccessfully.Should().BeTrue();
                    break;
                case 2 when Keys(player) is [var used, ..]:
                    Use(player, used);
                    break;
                case 3:
                    player.LetKeysFall();
                    break;
                case 4 when run.Alive > 0:
                    Kill(run, 1);
                    break;
            }

            if (step % 500 != 0) continue;
            _tick.Tick();
            var all = Keys(a).Concat(Keys(b)).Concat(run.KeysDown.Where(g => !g.Gone).Select(g => g.Item)).ToList();
            all.Distinct(ReferenceEqualityComparer.Instance).Count().Should().Be(all.Count, "a key is in one place only");
            foreach (var p in new[] { a, b })
            {
                p.Inventory.Items.Select(i => i.Position).Should().OnlyHaveUniqueItems();
                (p.Keys?.Count ?? 0).Should().Be(Keys(p).Count);
            }

            seen.UnionWith(all);
        }

#pragma warning restore CA5394
        seen.Count.Should().BeGreaterThanOrEqualTo(20);
    }

    [Fact]
    public void WithNobodyHoldingAKey_TheSweepCostsNothing()
    {
        var (run, _, _) = KeyFloor();
        for (var i = 0; i < 50; i++) Step(run);
        var allocated = long.MaxValue;
        AllocationProbe.Bytes(() =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) _tick.World.SweepKeys();
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        });
        allocated.Should().Be(0);
    }

    /// <summary>The thing a first boss leaves to call the second: he does not come back, so it loads only as the one that ends the phase, and it does not go from the ground</summary>
    [Fact]
    public void WhatABossLeavesToGoOn_StaysOnTheGroundForTheWholeRun()
    {
        const string Phase = "\"timeLimitSeconds\": 600, \"phases\": [ { \"at\": { \"x\": 500, \"y\": 500 }, \"spawn\": [ { \"monster\": 42, \"x\": 520, \"y\": 520 } ], \"keys\": [ { \"item\": 1, \"from\": [42], \"everyKills\": [1, 1] } ], \"until\": { \"used\": { \"item\": 1 } } } ]";
        var manager = _tick.Get<DungeonManager>();
        manager.Set([DungeonFile.Parse("cave.json", File(Phase))]);
        ((Action)(() => Validated(manager))).Should().NotThrow();
        var (run, copy) = Make(File(Phase));
        var player = Player(copy);
        Step(run);
        Kill(run, 1);
        _tick.Tick();

        _tick.ServerTick(400_000, maxDelta: 400_000); // past the 5 minutes of a drop
        var down = Down(copy).Should().ContainSingle().Which;
        Pick(player, copy, down);
        Use(player, Keys(player).Single());
        Step(run);
        Step(run);

        run.PhasesOver.Should().Be(1);
    }

    /// <summary>M3: a boss's key for the one seal loads though he does not come back, and waits on the ground for the whole run</summary>
    [Fact]
    public void WhatABossLeavesForTheSeal_StaysOnTheGroundForTheWholeRun()
    {
        const string Phase = "\"timeLimitSeconds\": 600, \"phases\": [ { \"at\": { \"x\": 500, \"y\": 500 }, \"spawn\": [ { \"monster\": 42, \"x\": 520, \"y\": 520 } ], \"objects\": [ { \"npc\": 50, \"x\": 503, \"y\": 500 } ], \"keys\": [ { \"item\": 1, \"from\": [42], \"everyKills\": [1, 1] } ], \"until\": { \"used\": { \"item\": 1, \"on\": 50 } } } ]";
        _tick.Get<IMonsterManager>().GetMonster(Seal).Returns(new MonsterData
        {
            Id = Seal, Name = "seal", TranslatedName = "Seal", Type = EEntityType.NPC, Hp = 1, Enchantments = new byte[6], Resists = new byte[11]
        });
        var manager = _tick.Get<DungeonManager>();
        manager.Set([DungeonFile.Parse("cave.json", File(Phase))]);
        ((Action)(() => Validated(manager))).Should().NotThrow();
        var (run, copy) = Make(File(Phase));
        var player = Player(copy);
        Step(run);
        Kill(run, 1);
        _tick.Tick();

        _tick.ServerTick(400_000, maxDelta: 400_000); // past the 5 minutes of a drop
        var down = Down(copy).Should().ContainSingle().Which;
        Pick(player, copy, down);
        Give(player, copy, Keys(player).Single(), SealsOf(copy).Single());
        Step(run);
        Step(run);

        run.PhasesOver.Should().Be(1);
    }

    [Fact]
    public void AKeyNumberTheRealmKnows_AKeyThatCouldRunOut_AndAWrongFile_AreRefused()
    {
        static string Phase(string keys, string until = "{ \"kills\": [1, 1] }", string extra = "", string back = ", \"backAfterSeconds\": 10") =>
            $"\"timeLimitSeconds\": 600, \"phases\": [ {{ \"at\": {{ \"x\": 500, \"y\": 500 }}, \"limitSeconds\": 600, \"spawn\": [ {{ \"monster\": 42, \"x\": 500, \"y\": 500{back} }} ], \"keys\": [ {keys} ], {extra} \"until\": {until} }} ]";

        void Check(string phase, uint[]? taken = null)
        {
            var manager = _tick.Get<DungeonManager>();
            manager.Set([DungeonFile.Parse("cave.json", File(phase))]);
            Validated(manager);
            manager.CheckKeyItems(taken?.ToHashSet() ?? []);
        }

        ((Action)(() => Check(Phase(OneKey)))).Should().NotThrow();
        foreach (var (phase, taken, why) in new (string, uint[]?, string)[]
                 {
                     (Phase(OneKey), [1], "gives or asks for"),
                     (Phase("""{ "item": 9, "from": [42], "everyKills": [1, 1] }"""), null, "not in item_proto"),
                     (Phase("""{ "item": 1, "from": [43], "everyKills": [1, 1] }"""), null, "never puts"),
                     (Phase(OneKey, back: ""), null, "never come back"),
                     (Phase(OneKey, back: "").Replace("\"monster\": 42", "\"oneOf\": [42, 43]", StringComparison.Ordinal), null, "only some of"),
                     (Phase("""{ "item": 1, "from": [42], "everyKills": [0, 5] }"""), null, "1 to 500"),
                     (Phase("""{ "item": 1, "from": [42], "everyKills": [1, 1], "opensInto": 3, "everyOpened": [1, 21] }"""), null, "1 to 20"),
                     (Phase(OneKey, extra: "\"mostInBag\": 46,"), null, "1 to 45"),
                     (Phase(OneKey, Seals), null, "no object"),
                     (Phase("""{ "item": 1, "from": [42], "everyKills": [1, 1], "false": true }""", """{ "used": { "item": 1 } }"""), null, "false key"),
                 })
        {
            var act = () => Check(phase, taken);
            act.Should().Throw<FatalLoadException>(why).Which.Message.Should().Contain(why);
        }
    }
}
