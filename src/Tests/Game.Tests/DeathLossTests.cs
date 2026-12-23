using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.API;
using Pallasite.Game.GuildWars;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>The experience a death by a monster takes (docs/design/game-loop-and-balance.md, 2.5): the rule, what is spared, and what he is told</summary>
public sealed class DeathLossTests
{
    [Theory]
    [InlineData(1_000_000u, 900_000u, 100, 100, 30_000u)] // 3 % of what the level needs
    [InlineData(1_000_000u, 20_000u, 100, 100, 20_000u)] // never more than he has: the level is not lost
    [InlineData(1_000_000u, 0u, 100, 100, 0u)]
    [InlineData(100_000_000u, 90_000_000u, 100, 100, 800_000u)] // the cap at the rate x1
    [InlineData(100_000_000u, 90_000_000u, 250, 100, 2_000_000u)] // the cap grows with the rate of the level
    [InlineData(1_000_000u, 900_000u, 100, 50, 15_000u)] // a dungeon that keeps half
    [InlineData(1_000_000u, 900_000u, 100, 0, 0u)] // a dungeon that keeps none
    public void WhatADeathTakes_IsAShareOfTheLevel_CappedByTheRate_AndNeverMoreThanHeHas(uint needed, uint current, int rate, int dungeon, uint expected) =>
        new DeathOptions().Lost(needed, current, rate, dungeon).Should().Be(expected);

    [Theory]
    [InlineData(3, 3, 10, 800_000L, true)]
    [InlineData(0, 3, 10, 800_000L, false)]
    [InlineData(3, 101, 10, 800_000L, false)]
    [InlineData(3, 3, 0, 800_000L, false)]
    [InlineData(3, 3, 251, 800_000L, false)]
    [InlineData(3, 3, 10, -1L, false)]
    public void TheOptions_AreCheckedAtTheStart(int oneIn, int share, int minLevel, long cap, bool valid) =>
        new DeathOptions { OneIn = oneIn, SharePercent = share, MinLevel = minLevel, CapBase = cap }.IsValid.Should().Be(valid);

    private sealed class FakeRules(int? percent) : ICopyRules
    {
        public int? DeathLossPercent => percent;
        public int ExperiencePercentOf(MonsterEntity monster) => 100;
        public bool NoDrops(MonsterEntity monster) => false;
        public void MonsterDied(MonsterEntity monster) { }
        public void PlayerDied(PlayerEntity player) { }
        public bool MayComeBack(PlayerEntity player) => true;
        public void Acted() { }
        public bool MayCall(int count) => true;
        public void Called(MonsterEntity monster) { }
    }

    private static async Task<(TickWorld World, PlayerEntity Player, MonsterEntity Mob, FakeConnectionLike Packets)> StandAsync(int level = 30, uint experience = 500_000)
    {
        var world = new TickWorld(mobs: 1, players: 1);
        await ((Pallasite.API.ILoadable)world.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var options = world.Get<IOptions<GameOptions>>().Value;
        options.Restart.HereSeconds = 0;
        options.Death.OneIn = 1; // every death asks for the loss: the roll is not what these tests are about
        var player = world.Players[0];
        player.Player.Level = (byte)level;
        player.Player.Experience = experience;
        world.Tick(10);
        world.Connections[0].Packets = [];
        return (world, player, world.Monsters[0], new FakeConnectionLike(world.Connections[0]));
    }

    private sealed record FakeConnectionLike(FakeConnection Connection)
    {
        public IEnumerable<CharacterPointChange> Changes => Connection.Packets!.OfType<CharacterPointChange>().Where(p => p.Type == (byte)EPoint.EXPERIENCE);
        public bool Told(string start) => Connection.Packets!.OfType<ChatOutcoming>().Any(c => c.Message.StartsWith(start, StringComparison.Ordinal));
    }

    private static void KillByMonster(TickWorld world, PlayerEntity player, MonsterEntity mob)
    {
        player.Damage(mob, EDamageType.NORMAL, 1_000_000);
        player.Dead.Should().BeTrue();
        world.Tick(11_000); // past the wait of a restart on the spot
    }

    [Fact]
    public async Task ARestartOnTheSpotAfterAMonster_TakesTheShare_AndTellsHimAsABookDoesAsync()
    {
        var (world, player, mob, seen) = await StandAsync();
        using var _w = world;
        var needed = player.GetPoint(EPoint.NEEDED_EXPERIENCE);
        KillByMonster(world, player, mob);

        player.Respawn(town: false);

        var lost = (uint)((long)needed * 3 / 100);
        player.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000 - lost);
        var change = seen.Changes.Should().ContainSingle().Subject;
        (change.Vid, change.Value, change.Amount).Should().Be((player.Vid, 500_000 - (int)lost, -(int)lost));
        seen.Told("You lost").Should().BeTrue();
    }

    [Fact]
    public async Task TheExperienceOfTheLevel_NeverGoesBelowItsStartAsync()
    {
        var (world, player, mob, _) = await StandAsync(experience: 10);
        using var _w = world;
        KillByMonster(world, player, mob);

        player.Respawn(town: false);

        player.GetPoint(EPoint.EXPERIENCE).Should().Be(0);
        player.GetPoint(EPoint.LEVEL).Should().Be(30);
    }

    [Theory]
    [InlineData("town")]
    [InlineData("below the level")]
    [InlineData("switched off")]
    public async Task WhatTheRuleSpares_LosesNothingAsync(string case_)
    {
        var (world, player, mob, seen) = await StandAsync(level: case_ == "below the level" ? 9 : 30);
        using var _w = world;
        if (case_ == "switched off") world.Get<IOptions<GameOptions>>().Value.Death.Enabled = false;
        KillByMonster(world, player, mob);

        player.Respawn(town: case_ == "town");

        player.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000);
        seen.Changes.Should().BeEmpty();
    }

    /// <summary>A war: nothing is lost, as the design says (a player's blow and a duel go through the same flag)</summary>
    [Fact]
    public async Task InAWar_EvenWhenAMonsterGivesTheLastBlow_LosesNothingAsync()
    {
        var wars = Substitute.For<IGuildWarRules>();
        wars.InWar(default!).ReturnsForAnyArgs(true);
        var world = new TickWorld(mobs: 1, players: 1, configure: s => s.AddSingleton(wars));
        using var _w = world;
        await ((Pallasite.API.ILoadable)world.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        world.Get<IOptions<GameOptions>>().Value.Death.OneIn = 1;
        world.Get<IOptions<GameOptions>>().Value.Restart.HereSeconds = 0;
        var victim = world.Players[0];
        victim.Player.Level = 30;
        victim.Player.Experience = 500_000;
        world.Tick(10);

        victim.Damage(world.Monsters[0], EDamageType.NORMAL, 1_000_000);
        world.Tick(11_000);
        victim.Dead.Should().BeTrue();
        victim.Respawn(town: false);

        victim.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000);
    }

    [Fact]
    public async Task LeavingTheGameDead_CountsAsARestartOnTheSpotAsync()
    {
        var (world, player, mob, _) = await StandAsync();
        using var _w = world;
        KillByMonster(world, player, mob);

#pragma warning disable VSTHRD103, CA1849 // the tick's own despawn: the rows are written by the async one
        player.OnDespawn();
#pragma warning restore VSTHRD103, CA1849

        player.Player.Experience.Should().BeLessThan(500_000);
    }

    [Fact]
    public async Task TheEffectThatSparesIt_IsUsedUpOnlyWhenThereWouldHaveBeenALossAsync()
    {
        var (world, player, mob, seen) = await StandAsync();
        using var _w = world;
        player.AddAffect(PlayerEntity.NoDeathLossAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true);
        KillByMonster(world, player, mob);
        player.HasAffect(PlayerEntity.NoDeathLossAffect).Should().BeTrue("the death itself does not take it");

        player.Respawn(town: false);

        player.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000);
        player.HasAffect(PlayerEntity.NoDeathLossAffect).Should().BeFalse("used up by the loss it spared");
        seen.Told("The effect").Should().BeTrue();
    }

    [Fact]
    public async Task TheEffectThatSparesIt_StaysWhenNothingWouldHaveBeenLostAsync()
    {
        var (world, player, mob, _) = await StandAsync(level: 9);
        using var _w = world;
        player.AddAffect(PlayerEntity.NoDeathLossAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true);
        KillByMonster(world, player, mob);

        player.Respawn(town: false);

        player.HasAffect(PlayerEntity.NoDeathLossAffect).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(100, true)]
    public async Task ADungeonsFile_DecidesTheLoss_OrTheNormalRuleHoldsAsync(int percent, bool loses)
    {
        var (world, player, mob, _) = await StandAsync();
        using var _w = world;
        ((Map)player.Map!).Rules = new FakeRules(percent); // the map he stands on asks the rules of its copy; the base map does the same here
        KillByMonster(world, player, mob);

        player.Respawn(town: false);

        (player.GetPoint(EPoint.EXPERIENCE) < 500_000).Should().Be(loses);
    }

    [Fact]
    public void ADungeonFile_MayKeepAShareOfTheLoss_From0To100()
    {
        const string Good = """
            { "id": "cave", "map": "test_map", "deathLossPercent": 50,
              "entry": { "npc": 9000, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
              "exit": { "map": "test_map", "x": 600, "y": 600 }, "timeLimitSeconds": 600 }
            """;

        DungeonFile.Parse("cave.json", Good).DeathLossPercent.Should().Be(50);
        var parse = () => DungeonFile.Parse("cave.json", Good.Replace("50,", "101,"));
        parse.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("deathLossPercent");
    }
}
