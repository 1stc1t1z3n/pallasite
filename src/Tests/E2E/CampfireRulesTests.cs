using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Features;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Fishing;
using Pallasite.Game.Extensions;
using Pallasite.Game.Matches;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Where a campfire may be lit, that nobody can hurt it, and what the grill refuses (docs/design/fishing.md)</summary>
[Collection("E2E")]
public sealed class CampfireRulesTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private const uint Door = 10_003;

    private static readonly string Extras = $$"""
        "campfireItem": {{TestServer.CampfireItem}}, "grill": [ { "from": {{TestServer.Perch}}, "to": {{TestServer.GrilledPerch}} } ],
        """;

    private static readonly string TroutExtras = $$"""
        "campfireItem": {{TestServer.CampfireItem}}, "grill": [ { "from": {{TestServer.Perch}}, "to": {{TestServer.GrilledTrout}} } ],
        """;

    /// <summary>The monsters of the seed and a door that is a portal of the same map</summary>
    private sealed class WithADoor(IMonsterManager monsters) : IMonsterManager, ILoadable
    {
        private static readonly MonsterData Portal = new()
        {
            Id = Door, Name = "c 1 1", TranslatedName = "c 1 1", Type = EEntityType.GOTO, Level = 70, Hp = 1, DamageRange = [1, 1],
            Enchantments = new byte[6], Resists = new byte[11],
        };

        public Task LoadAsync(CancellationToken token = default) => monsters.LoadAsync(token);
        public MonsterData? GetMonster(uint id) => id == Door ? Portal : monsters.GetMonster(id);
        public ImmutableArray<MonsterData> GetMonsters() => [.. monsters.GetMonsters(), Portal];
    }

    private static Task<(TestServer Server, HeadlessClient Bot, PlayerEntity Player, ItemInstance Rod, ItemInstance Bait)> StartAsync(
        string file, CancellationToken ct, Action<FishingOptions>? options = null, string[]? skillRows = null, EPlayerClassGendered job = EPlayerClassGendered.SURA_MALE,
        Action<Microsoft.Extensions.DependencyInjection.IServiceCollection>? more = null) =>
        FishingTests.StartAsync(file, o =>
        {
            o.CampfireVnum = TestServer.CampfireNpc;
            options?.Invoke(o);
        }, ct, skillRows, job, more);

    private static async Task<ItemInstance> UseTheFireItemAsync(TestServer server, HeadlessClient bot, PlayerEntity player, CancellationToken ct)
    {
        var item = await server.GiveItemAsync(player, TestServer.CampfireItem);
        await bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct);
        return item;
    }

    private static async Task<MonsterEntity> LightAsync(TestServer server, HeadlessClient bot, PlayerEntity player, CancellationToken ct)
    {
        await UseTheFireItemAsync(server, bot, player, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Campfire is not null), "the fire is lit", ct);
        var fire = player.Campfire!.Fire;
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == fire.Vid, Wait, ct);
        return fire;
    }

    private static async Task AssertRefusedAsync(TestServer server, HeadlessClient bot, PlayerEntity player, ItemInstance item, CancellationToken ct)
    {
        await bot.SyncAsync(ct);
        await Task.Delay(700, ct); // the refusal is a line of text: its words belong to the rule that refuses (the place, or a match)
        player.Campfire.Should().BeNull("no fire");
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, item), "the item stays"));
        var fires = 0;
        await server.OnTheTickAsync(() => fires = player.Map!.Entities.OfType<MonsterEntity>().Count(m => m.CampfireOf is not null));
        fires.Should().Be(0);
    }

    [Theory]
    [InlineData("water")]
    [InlineData("wall")]
    [InlineData("war")]
    public async Task AFire_IsRefused_InTheWater_OnGroundNobodyWalks_AndInAWarFieldAsync(string where)
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(FishingTests.File("always", extra: Extras), ct);
        await using var _ = server;
        await using var __ = bot;
        await server.OnTheTickAsync(() =>
        {
            switch (where)
            {
                case "water": player.Move(TestServer.StartX, TestServer.StartY + 350); player.Rotation = 0; break; // the fire would be at +450: water
                case "wall": player.Move(TestServer.StartX + 350, TestServer.StartY); player.Rotation = 90; break; // at +450: a wall
                default: player.AddAffect(222 /* the war flag */, EApplyType.NONE, 0, 0, 60, 0, evenIfZero: true); break;
            }
        });

        var item = await UseTheFireItemAsync(server, bot, player, ct);

        await AssertRefusedAsync(server, bot, player, item, ct);
    }

    [Fact]
    public async Task AFire_IsRefused_BesideAPortalAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(FishingTests.File("always", extra: Extras), ct, more: s =>
        {
            var monsters = s.Single(x => x.ServiceType == typeof(IMonsterManager) && !x.IsKeyedService);
            s.Remove(monsters);
            s.AddSingleton<IMonsterManager>(p => new WithADoor((IMonsterManager)(monsters.ImplementationFactory?.Invoke(p) ?? ActivatorUtilities.CreateInstance(p, monsters.ImplementationType!))));
        });
        await using var _ = server;
        await using var __ = bot;
        var door = server.SpawnMonster(Door, player.PositionX, player.PositionY + 300);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == door.Vid, Wait, ct);

        var item = await UseTheFireItemAsync(server, bot, player, ct);

        await AssertRefusedAsync(server, bot, player, item, ct);
    }

    [Fact]
    public async Task AFire_IsRefused_InAnArenaAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(FishingTests.File("always", extra: Extras), ct);
        await using var _ = server;
        await using var __ = bot;
        var (other, _) = await server.EnterGameAsync("rival", "Rival", ct);
        await using var ___ = other;
        var service = server.Services.GetRequiredService<ArenaService>();
        var site = new ArenaSite(TestServer.MapName, [(800, 800), (802, 800)], [(810, 800), (812, 800)]);
        var started = default(MatchStartResult);
        await server.OnTheTickAsync(() => started = service.TryStart([player.Player.Id], [server.Player("Rival").Player.Id], 20, site));
        started.Started.Should().BeTrue($"{started.Why}");
        await Task.WhenAll(server.FollowWarpAsync("angler", bot, "Angler", ct), server.FollowWarpAsync("rival", other, "Rival", ct));
        player = (PlayerEntity)server.Player("Angler");
        player.InMatch.Should().BeTrue();

        var item = await UseTheFireItemAsync(server, bot, player, ct);

        await AssertRefusedAsync(server, bot, player, item, ct);
    }

    [Fact]
    public async Task ACampfire_IsNobodysTarget_ABlowASkillAndAnAreaDoNothingToIt_AndItGivesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, _) = await StartAsync(FishingTests.File("always", extra: Extras), ct, skillRows: [HiddenAreaSkillTests.SpinAsInTheData], job: EPlayerClassGendered.WARRIOR_MALE);
        await using var _ = server;
        await using var __ = bot;
        await server.OnTheTickAsync(() =>
        {
            player.RemoveItem(rod); // the rod is out of the hand: only the rules of a hit are left to refuse
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.THREE_WAY_CUT, ESkillLevel.NORMAL17);
            player.Skills.SetLevel(ESkill.SWORD_SPIN, ESkillLevel.NORMAL17);
            player.Mana = player.GetPoint(EPoint.MAX_SP);
        });
        var fire = await LightAsync(server, bot, player, ct);
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 150, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Wait, ct);
        var (health, experience) = await server.ReadAsync(() => (fire.Health, player.Player.Experience));

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.SWORD_SPIN, TargetVid = 0 }, ct); // the area covers the fire and the dog
        await bot.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = ESkill.SWORD_SPIN }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(dog.Health < (int)dog.Proto.Hp), "the area hurt the dog: the hits work", ct);
        await bot.SyncAsync(ct);
        fire.Health.Should().Be(health, "the area");
        await Task.Delay(1500, ct);
        await bot.SendAsync(new Attack { Vid = fire.Vid }, ct); // a blow
        await bot.SyncAsync(ct);
        await Task.Delay(1500, ct);
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.THREE_WAY_CUT, TargetVid = (int)fire.Vid }, ct); // a skill on it
        await bot.SendAsync(new Attack { Vid = fire.Vid, SkillMotion = ESkill.THREE_WAY_CUT }, ct);
        await bot.SyncAsync(ct);
        await Task.Delay(1000, ct);

        fire.Health.Should().Be(health);
        fire.Dead.Should().BeFalse();
        player.Player.Experience.Should().Be(experience, "no experience");
        var onTheMap = default(IEntity);
        await server.OnTheTickAsync(() => onTheMap = player.Map!.GetEntity(fire.Vid));
        onTheMap.Should().BeSameAs(fire);
        fire.Group.Should().BeNull("it is in no group: nothing counts it to respawn");
    }

    [Fact]
    public async Task AFireThatSomethingElseTakesFromTheMap_IsNotTheOwnersFireAnyMoreAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(FishingTests.File("always", extra: Extras), ct);
        await using var _ = server;
        await using var __ = bot;
        var fire = await LightAsync(server, bot, player, ct);

        await server.OnTheTickAsync(() => fire.Map!.DespawnEntity(fire));

        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Campfire is null), "the owner has no fire", ct);
        var again = await LightAsync(server, bot, player, ct);
        again.Should().NotBeSameAs(fire, "he may light another");
    }

    [Fact]
    public async Task ACampfireThatBurnsOut_LeavesNothingBehind_NoDropNoRespawnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(FishingTests.File("always", extra: Extras), ct, o => o.CampfireSeconds = 1);
        await using var _ = server;
        await using var __ = bot;
        var fire = await LightAsync(server, bot, player, ct);
        var map = player.Map!;
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Campfire is null), "the fire is out", ct);
        await Task.Delay(1500, ct);

        var left = 0;
        await server.OnTheTickAsync(() => left = map.Entities.Count(e => e is MonsterEntity { Proto.Id: TestServer.CampfireNpc }));
        left.Should().Be(0, "it is not put back, and it left no item on the ground");
        await server.OnTheTickAsync(() => map.Entities.Should().NotContain(e => ReferenceEquals(e, fire)));
    }

    private static async Task<(TestServer Server, HeadlessClient Bot, PlayerEntity Player, MonsterEntity Fire, ItemInstance Fish)> GrillSceneAsync(string extras, CancellationToken ct)
    {
        var (server, bot, player, _, _) = await StartAsync(FishingTests.File("always", extra: extras), ct);
        var fire = await LightAsync(server, bot, player, ct);
        var fish = await server.GiveItemAsync(player, TestServer.Perch, i => i.Count = 5);
        return (server, bot, player, fire, fish);
    }

    private static Task GiveAsync(HeadlessClient bot, MonsterEntity fire, ItemInstance item, CancellationToken ct) =>
        bot.SendAsync(new ItemGive { TargetVid = fire.Vid, Window = item.Window, Position = (ushort)item.Position, Count = 5 }, ct);

    private static void NothingChanged(PlayerEntity player, ItemInstance fish)
    {
        player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, fish) && i.Count == 5, "the fish stay");
        player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.GrilledPerch || i.ItemId == TestServer.GrilledTrout);
    }

    [Fact]
    public async Task TheGrill_WithAFullBag_ChangesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, fire, fish) = await GrillSceneAsync(TroutExtras, ct); // five items for one freed place
        await using var _ = server;
        await using var __ = bot;
        await server.OnTheTickAsync(() =>
        {
            while (player.Bag.TryPlaceFirstFree(new ItemInstance { ItemId = TestServer.FishingBook, Count = 1 })) { }
        });

        await GiveAsync(bot, fire, fish, ct);

        await FishingTests.SaysAsync(bot, Texts.Angling.NoRoom, ct);
        await server.OnTheTickAsync(() => NothingChanged(player, fish));
    }

    [Fact]
    public async Task TheGrill_WithAHeldStack_ChangesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, fire, fish) = await GrillSceneAsync(Extras, ct);
        await using var _ = server;
        await using var __ = bot;
        await server.OnTheTickAsync(() => player.Bag.Mark(fish)); // a write of it is in flight

        await GiveAsync(bot, fire, fish, ct);

        await bot.SyncAsync(ct);
        await Task.Delay(500, ct); // the give of a held stack is refused with no word
        await server.OnTheTickAsync(() => NothingChanged(player, fish));
    }

    [Fact]
    public async Task TheGrill_FromTooFar_ChangesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, fire, fish) = await GrillSceneAsync(Extras, ct);
        await using var _ = server;
        await using var __ = bot;
        await server.OnTheTickAsync(() => player.Move(player.PositionX - 350, player.PositionY));

        await GiveAsync(bot, fire, fish, ct);

        await FishingTests.SaysAsync(bot, Texts.Angling.CampfireTooFar, ct);
        await server.OnTheTickAsync(() => NothingChanged(player, fish));
    }

    [Fact]
    public async Task TheGrill_WithAFishThatIsNotOnTheMap_ChangesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, fire, fish) = await GrillSceneAsync(Extras, ct);
        await using var _ = server;
        await using var __ = bot;
        var bait = await server.GiveItemAsync(player, TestServer.FishingBait, i => i.Count = 5);

        await GiveAsync(bot, fire, bait, ct);

        await FishingTests.SaysAsync(bot, Texts.Angling.CampfireNotFish, ct);
        await server.OnTheTickAsync(() => NothingChanged(player, fish));
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, bait) && i.Count == 5));
    }
}
