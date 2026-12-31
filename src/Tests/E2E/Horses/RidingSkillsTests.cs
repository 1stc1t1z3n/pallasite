using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The Horse Riding Manual and the riding skills: the refusals keep the manual, a read uses it up, a success gives a point and starts the wait, the skills need a military horse</summary>
public sealed class RidingSkillsTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    // 137: numbers set (a hit of 100, 10 SP, a cooldown of 1 s); 138: a row with no numbers
    private static readonly string[] Rows =
    [
        "137\tHorsebackSlash\t5\t1\t40\t0\tHP\t-100\t10\t0\t0\t1\t-100\t0\tATTACK,SPLASH\t\tNONE\t0\t0\t\t0\t0\tMELEE\t4\t1\t0\t200",
        "140\tArrowStorm\t5\t1\t40\t0\tHP\t-60\t10\t0\t0\t1\t-60\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tRANGE\t1\t1\t2000\t0",
        "131\tHorseSummon\t5\t1\t40\t0\tHP\t-100\t10\t0\t0\t1\t-100\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMELEE\t1\t1\t500\t0",
        "138\tHorseStump\t5\t1\t40\t0\tHP\t\t\t0\t0\t\t\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMELEE\t1\t1\t500\t0",
    ];

    [Fact]
    public async Task TheManual_IsRefusedKept_ReadWinsALoseUsesItUp_AndTheSkillsNeedAMilitaryHorseAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { SkillRows = Rows, GameSettings = o => o.Horse.ManualItem = TestServer.RidingManual };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("Riding1", "Riding1", ct);
        await using var _b = bot;
        var p = (PlayerEntity)server.Player("Riding1");
        await server.OnTheTickAsync(() =>
        {
            p.Player.Level = 49;
            p.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            p.GiveHorse(21);
            p.Mana = 500;
        });
        for (var i = 0; i < 4; i++) await server.GiveItemAsync(p, TestServer.RidingManual);
        int Manuals() => p.Inventory.Items.ToArray().Where(i => i.ItemId == TestServer.RidingManual).Sum(i => i.Count);

        async Task ReadAsync(Text said, params object[] args)
        {
            var wait = bot.WaitForAsync<ChatOutcoming>(m => m.Message == said.Format(Language.Pt, args), Timeout, ct);
            var manual = await server.ReadAsync(() => p.Inventory.Items.ToArray().First(i => i.ItemId == TestServer.RidingManual));
            await bot.SendAsync(new ItemUse { Window = manual.Window, Position = (ushort)manual.Position }, ct);
            await wait;
        }

        // below the level: refused, the manual stays
        await ReadAsync(Texts.Horse.ManualNeedLevel, 50);
        await server.OnTheTickAsync(() => Manuals().Should().Be(4));

        // a win: the manual is used up, one point, and the wait starts
        await server.OnTheTickAsync(() =>
        {
            p.Player.Level = 60;
            p.RollInclusive = (min, _) => min; // the d100 gives 1 and the hours the lowest
        });
        await ReadAsync(Texts.Horse.ManualWon);
        await server.OnTheTickAsync(() => Manuals().Should().Be(3));
        p.RidingPoints.Should().Be(1);

        // the wait: refused, the manual stays
        var waiting = bot.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("Ainda tens de esperar", StringComparison.Ordinal), Timeout, ct);
        var again = await server.ReadAsync(() => p.Inventory.Items.ToArray().First(i => i.ItemId == TestServer.RidingManual));
        await bot.SendAsync(new ItemUse { Window = again.Window, Position = (ushort)again.Position }, ct);
        await waiting;
        await server.OnTheTickAsync(() => Manuals().Should().Be(3));

        // the book that skips a wait works here; a lost read uses the manual up, gives nothing and does not start the wait
        await server.OnTheTickAsync(() =>
        {
            p.AddAffect(PlayerSkills.NoBookDelayAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true);
            p.RollInclusive = (min, max) => max == 100 ? 100 : min;
        });
        await ReadAsync(Texts.Horse.ManualFailed);
        await server.OnTheTickAsync(() => Manuals().Should().Be(2));
        p.RidingPoints.Should().Be(1);
        await server.OnTheTickAsync(() => p.HasAffect(PlayerSkills.NoBookDelayAffect).Should().BeFalse());

        // spending the point: level 1 of Horseback Slash
        await bot.ChatAsync("/skillup 137", ct);
        for (var i = 0; i < 50 && p.RidingPoints != 0; i++) await Task.Delay(100, ct);
        p.RidingPoints.Should().Be(0);
        p.Skills[ESkill.HORSE_WILD_ATTACK]!.Level.Should().Be(ESkillLevel.NORMAL01);

        // on foot the skill is refused with its text; on a military horse it works and costs its SP
        var onFoot = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Horse.RidingNeedsHorse.Format(Language.Pt), Timeout, ct);
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.HORSE_WILD_ATTACK }, ct);
        await onFoot;
        await server.OnTheTickAsync(() => p.GetOnHorse(anywhere: true));
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.HORSE_WILD_ATTACK }, ct);
        for (var i = 0; i < 50 && p.Mana == 500; i++) await Task.Delay(100, ct);
        p.Mana.Should().Be(490);

        // a skill whose row has no numbers is learnt but refuses its use
        await server.OnTheTickAsync(() => p.Skills.SetLevel(ESkill.HORSE_CHARGE, ESkillLevel.NORMAL01));
        var notSet = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Horse.RidingNotSet.Format(Language.Pt), Timeout, ct);
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.HORSE_CHARGE }, ct);
        await notSet;

        // every riding skill of the class at M1: nothing to give, the manual stays
        await server.OnTheTickAsync(() =>
        {
            foreach (var s in new[] { ESkill.HORSE_WILD_ATTACK, ESkill.HORSE_CHARGE, ESkill.HORSE_ESCAPE }) p.Skills.SetLevel(s, ESkillLevel.MASTER_M1);
        });
        await ReadAsync(Texts.Horse.ManualAllDone);
        await server.OnTheTickAsync(() => Manuals().Should().Be(2));
    }

    /// <summary>On a military horse with a row set, the hit goes through the ordinary pipeline: Horseback Slash on a monster, the ninja's Arrow Storm shot at one</summary>
    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, ESkill.HORSE_WILD_ATTACK)]
    [InlineData(EPlayerClassGendered.NINJA_FEMALE, ESkill.HORSE_WILD_ATTACK_RANGE)]
    public async Task ARidingSkill_OnAMilitaryHorse_HurtsAMonsterAsync(EPlayerClassGendered job, ESkill skill)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { SkillRows = Rows, GameSettings = o => o.Battle.HitBudgetSwings = 0 };
        await server.InitializeAsync();
        var name = "Rider" + (int)skill;
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, job);
        await using var _b = bot;
        var p = (PlayerEntity)server.Player(name);
        var ranged = skill == ESkill.HORSE_WILD_ATTACK_RANGE;
        if (ranged)
        {
            foreach (var (vnum, count) in new[] { (TestServer.Bow, (byte)1), (TestServer.Arrows, (byte)50) })
            {
                await server.GiveItemAsync(p, vnum, i => i.Count = count);
                var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == vnum, Timeout, ct);
                await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
                await bot.WaitForAsync<SetItem>(i => i.ItemId == vnum && i.Position != slot.Position, Timeout, ct);
            }
        }

        await server.OnTheTickAsync(() =>
        {
            p.SetPoint(EPoint.LEVEL, 60);
            p.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            p.Skills.SetLevel(skill, ESkillLevel.NORMAL17);
            p.GiveHorse(21);
            p.Mana = 500;
            p.GetOnHorse(anywhere: true);
        });
        p.MountVnum.Should().NotBe(0u);
        var dog = server.SpawnMonster(TestServer.WildDog, p.PositionX + (ranged ? 300 : 100), p.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        var full = dog.Health;

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = (int)dog.Vid }, ct);
        if (ranged)
        {
            await bot.SendAsync(new FlyTargeting { TargetVid = dog.Vid, X = dog.PositionX, Y = dog.PositionY }, ct);
            for (var i = 0; i < 5; i++) await bot.SendAsync(new Shoot { Type = (byte)skill }, ct);
        }
        else
        {
            await bot.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = skill }, ct);
        }

        await bot.SyncAsync(ct);
        dog.Health.Should().BeLessThan(full, "{0} hit it from the saddle", skill);
    }

    /// <summary>A riding point goes only into the four riding skills, though the table calls other skills horse skills; a reset of the class skills keeps the riding skills</summary>
    [Fact]
    public async Task ARidingPoint_GoesOnlyIntoTheRidingSkills_AndAResetKeepsThemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { SkillRows = Rows };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("Riding7", "Riding7", ct);
        await using var _b = bot;
        var p = (PlayerEntity)server.Player("Riding7");
        await server.OnTheTickAsync(() =>
        {
            p.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            p.AddPoint(EPoint.HORSE_SKILL, 1);
        });
        p.RidingPoints.Should().Be(1);
        await bot.ChatAsync("/skillup 131", ct);
        await bot.SyncAsync(ct);
        p.RidingPoints.Should().Be(1, "Horse Summon is not a riding skill");
        p.Skills[ESkill.HORSE_SUMMON]!.Level.Should().Be(ESkillLevel.UNLEARNED);

        await server.OnTheTickAsync(() =>
        {
            p.Skills.SetLevel(ESkill.HORSE_WILD_ATTACK, ESkillLevel.NORMAL05);
            p.Skills.ClearSkills();
            p.Skills.ClearSubSkills();
        });
        p.Skills[ESkill.HORSE_WILD_ATTACK]!.Level.Should().Be(ESkillLevel.NORMAL05, "a reset of the skills does not touch the riding skills");
        p.RidingPoints.Should().Be(1);
    }
}
