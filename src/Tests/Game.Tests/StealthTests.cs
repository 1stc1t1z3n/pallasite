using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>The stealth (a flag and no point) ends with the player's own act against somebody; a buff on himself and a hit he takes leave it</summary>
public sealed class StealthTests
{
    // 34: the stealth, a flag for a minute; 32: an offensive skill; 35: a buff on himself (speed for a minute)
    private const string Table =
        "34\tStealth\t2\t1\t40\t0\tNONE\t0\t0\t60\t0\t0\t0\t0\t\tEUNHYUNG\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t1000\t0\n" +
        "32\tFastAttack\t2\t1\t40\t0\tNONE\t-300\t0\t0\t0\t0\t-300\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMELEE\t3\t1\t500\t0\n" +
        "5\tDash\t1\t1\t40\t0\tHP\t-300\t0\t0\t0\t0\t-300\t0\tATTACK,USE_MELEE_DAMAGE,SPLASH,CRUSH\t\tMOV_SPEED\t150\t3\t\t0\t0\tMELEE\t4\t1\t0\t200\n" +
        "35\tSwiftness\t2\t1\t40\t0\tMOV_SPEED\t20\t0\t60\t0\t0\t20\t0\t\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t1000\t0\n";

    private static async Task<(TickWorld World, PlayerEntity Player, MonsterEntity Mob, string Root)> HiddenAsync()
    {
        var root = Directory.CreateTempSubdirectory("qc-stealth-").FullName;
        await File.WriteAllTextAsync(Path.Combine(root, "skilltable.txt"), Table, TestContext.Current.CancellationToken);
#pragma warning disable CA2000 // the world is disposed by the caller, the files with it
        var files = new PhysicalFileProvider(root);
        var world = new TickWorld(mobs: 1, players: 1, unpacedAttacks: true, data: files, firstPlayerId: 1000);
#pragma warning restore CA2000
        await ((SkillManager)world.Get<ISkillManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var player = world.Players[0];
        player.SetPoint(EPoint.LEVEL, 30);
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        foreach (var skill in new[] { ESkill.STEALTH, ESkill.FAST_ATTACK, ESkill.POISONOUS_CLOUD })
            player.Skills.SetLevel(skill, ESkillLevel.NORMAL17);
        player.Mana = 500;
        player.Health = int.MaxValue;
        world.Monsters[0].Health = long.MaxValue / 2;
        world.Monsters[0].Stop(); // it stays where it is, in reach
        world.Monsters[0].PositionX = player.PositionX;
        world.Monsters[0].PositionY = player.PositionY;
        player.Skills.UseActiveSkill(ESkill.STEALTH).Should().BeTrue();
        Concealed(player).Should().BeTrue("the stealth is on");
        return (world, player, world.Monsters[0], root);
    }

    private static bool Concealed(PlayerEntity player) => (player.AffectFlags & (ulong)EAffectFlags.EUNHYUNG) != 0;

    [Fact]
    public async Task APlainHit_EndsIt_AndTheOnesAroundAreToldAsync()
    {
        var (world, player, mob, root) = await HiddenAsync();
        using var _ = world;
        world.Connections[0].Packets = [];

        AttackHandler.Apply(world.Connections[0], new Pallasite.API.Packets.Attack { Vid = mob.Vid }, NullLogger<AttackHandler>.Instance,
            world.Get<PvpManager>());

        Concealed(player).Should().BeFalse();
        world.Connections[0].Packets!.OfType<Pallasite.API.Packets.AffectRemove>().Should().ContainSingle(p => p.Type == (uint)ESkill.STEALTH);
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task AShotAtSomebody_EndsItAsync()
    {
        var (world, player, mob, root) = await HiddenAsync();
        using var _ = world;

        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());
        player.Shoot(0, world.Get<PvpManager>()); // no bow: nothing flies, and still he showed himself

        Concealed(player).Should().BeFalse();
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task AnOffensiveSkill_EndsItAsync()
    {
        var (world, player, mob, root) = await HiddenAsync();
        using var _ = world;

        player.Skills.UseActiveSkill(ESkill.FAST_ATTACK, mob).Should().BeTrue();

        Concealed(player).Should().BeFalse();
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task ABuffOnHimself_AndThePoisonHeTakes_LeaveItAsync()
    {
        var (world, player, mob, root) = await HiddenAsync();
        using var _ = world;

        player.Skills.UseActiveSkill(ESkill.POISONOUS_CLOUD).Should().BeTrue();
        Concealed(player).Should().BeTrue("a buff is not an act against somebody");

        player.Damage(mob, EDamageType.POISON, 5);
        Concealed(player).Should().BeTrue("poison and burning go on without showing him (docs/design/world/visibility.md)");
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task AHitThatLandsOnHim_EndsItAsync()
    {
        var (world, player, mob, root) = await HiddenAsync();
        using var _ = world;

        player.Damage(mob, EDamageType.NORMAL, 5);

        Concealed(player).Should().BeFalse("a hit that lands on him (an area, a monster that strikes around itself) shows him: no damage without a body");
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task TheSecondUseOfACharge_WhichHitsWithoutBeingPaidAgain_EndsItAsync()
    {
        var root = Directory.CreateTempSubdirectory("qc-stealth-").FullName;
        await File.WriteAllTextAsync(Path.Combine(root, "skilltable.txt"), Table, TestContext.Current.CancellationToken);
#pragma warning disable CA2000
        var files = new PhysicalFileProvider(root);
        using var world = new TickWorld(mobs: 1, players: 1, unpacedAttacks: true, data: files, firstPlayerId: 1000);
#pragma warning restore CA2000
        await ((SkillManager)world.Get<ISkillManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var player = world.Players[0];
        player.Player.PlayerClass = Pallasite.API.Game.Types.Players.EPlayerClassGendered.WARRIOR_MALE;
        player.SetPoint(EPoint.LEVEL, 30);
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        player.Skills.SetLevel(ESkill.DASH, ESkillLevel.NORMAL17);
        player.Mana = 500;
        player.Health = int.MaxValue;
        var mob = world.Monsters[0];
        mob.Health = long.MaxValue / 2;
        mob.Stop();
        mob.PositionX = player.PositionX;
        mob.PositionY = player.PositionY;
        player.Skills.UseActiveSkill(ESkill.DASH).Should().BeTrue("the first use only makes him fast");
        player.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true);
        Concealed(player).Should().BeTrue();

        player.Skills.UseActiveSkill(ESkill.DASH, mob).Should().BeTrue("the second use hits");

        Concealed(player).Should().BeFalse("a hit of a skill shows him, also when the use was not paid again");
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task AShotOfAFormThatShoots_EndsItAsync()
    {
        var (world, player, mob, root) = await HiddenAsync();
        using var _ = world;
        mob.Proto.BattleType = EBattleType.RANGE;
        mob.Proto.AttackRange = 1500;
        player.StaffForm(mob.EntityClass);

        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());
        player.Shoot(0, world.Get<PvpManager>());

        Concealed(player).Should().BeFalse();
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task AnotherPlayersStealth_IsNotTakenOffByAShorterOneAsync()
    {
        var root = Directory.CreateTempSubdirectory("qc-stealth-").FullName;
        await File.WriteAllTextAsync(Path.Combine(root, "skilltable.txt"), Table, TestContext.Current.CancellationToken);
#pragma warning disable CA2000
        var files = new PhysicalFileProvider(root);
        using var world = new TickWorld(mobs: 0, players: 2, data: files, firstPlayerId: 1000);
#pragma warning restore CA2000
        await ((SkillManager)world.Get<ISkillManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var (caster, friend) = (world.Players[0], world.Players[1]);
        caster.SetPoint(EPoint.LEVEL, 30);
        caster.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        caster.Skills.SetLevel(ESkill.STEALTH, ESkillLevel.NORMAL17);
        caster.Mana = 500;
        friend.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 600, 0, evenIfZero: true);

        caster.Skills.UseActiveSkill(ESkill.STEALTH, friend).Should().BeFalse("his 60 s do not take the place of her 600 s");
        caster.Mana.Should().Be(500, "and nothing is paid");

        friend.RemoveAffects((uint)ESkill.STEALTH);
        friend.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 10, 0, evenIfZero: true);
        caster.Skills.UseActiveSkill(ESkill.STEALTH, friend).Should().BeTrue("a longer one takes the place of a shorter one");
        Directory.Delete(root, true);
    }
}
