using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>A player's skill against monsters with SP drain (docs/design/monsters/monster-magic-blows.md)</summary>
public class MonsterSpiritDrainSkillTests
{
    // a spin around its user, a fixed 300 on every victim within 5000, 10 at most, no cooldown
    private const string Table =
        "32\tFastAttack\t1\t1\t40\t0\tNONE\t-300\t0\t0\t0\t0\t-300\t0\tATTACK,SELF_ONLY,SPLASH\t\tNONE\t0\t0\t\t0\t0\tMELEE\t10\t1\t0\t5000\n";

    [Theory]
    [InlineData(10, "", 100)] // ten drainers, 30 SP each, little SP left: it ends at none
    [InlineData(1, "100", 100)] // the SP is just the cost: the cost is paid first and the drain finds nothing
    public async Task AnAreaSkillOnDrainers_NeverTakesMoreSpiritThanThereIsAsync(int drainers, string cost, int spirit)
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("qc-drain-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "skilltable.txt"), Table, ct);
            using var files = new PhysicalFileProvider(root);
            using var world = new TickWorld(mobs: drainers, players: 1, data: files);
            var skills = (SkillManager)world.Get<ISkillManager>();
            await skills.LoadAsync(ct);
            skills.GetSkill(ESkill.FAST_ATTACK)!.SpCostPoly = cost;
            var player = world.Players[0];
            player.SetPoint(EPoint.LEVEL, 30);
            player.Player.MaxSp = 5000;
            player.MaxChanged();
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.FAST_ATTACK, ESkillLevel.NORMAL17);
            var mobs = world.Monsters;
            mobs[0].Proto.DrainSp = 30;
            foreach (var mob in mobs) mob.Health = long.MaxValue / 2;
            player.Mana = spirit;

            player.Skills.UseActiveSkill(ESkill.FAST_ATTACK).Should().BeTrue();

            mobs.Should().OnlyContain(m => m.Health < long.MaxValue / 2, "the skill hits them all");
            player.Mana.Should().Be(0);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
