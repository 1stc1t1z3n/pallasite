using System.Reflection;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API;
using Pallasite.Core.Constants;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Tests;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Skills;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>
/// Rules of the classic game whose number is known, compared with what the server does by default (docs/qa/classic-parity.md).
/// Every expected value here comes from the page named above it, or, where it says "no public source", from the
/// project's own check; never from our code.
/// A change that breaks one of these changes the game: it needs the owner.
/// </summary>
public class ClassicParityTests
{
    private static JobManager Jobs() =>
        new(NullLogger<JobManager>.Instance, new ConfigurationBuilder().AddPallasiteDefaults().Build());

    // https://ro-wiki.metin2.gameforge.com/index.php/Status
    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, 6, 4, 3, 3)]
    [InlineData(EPlayerClassGendered.NINJA_FEMALE, 4, 3, 6, 3)]
    [InlineData(EPlayerClassGendered.SURA_MALE, 5, 3, 3, 5)]
    [InlineData(EPlayerClassGendered.SHAMAN_FEMALE, 3, 4, 3, 6)]
    public void StartingStats(EPlayerClassGendered playerClass, int str, int vit, int dex, int intelligence)
    {
        var job = Jobs().Get(playerClass);

        ((int)job.St, (int)job.Ht, (int)job.Dx, (int)job.Iq).Should().Be((str, vit, dex, intelligence));
        (job.HpPerHt, job.SpPerIq).Should().Be((40u, 20u)); // the same page: 40 HP a point of VIT, 20 SP a point of INT
    }

    // https://ro-wiki.metin2.gameforge.com/index.php/Status (warrior and sura: 2 attack a point of STR)
    [Theory]
    [InlineData(1u, 6u)]
    [InlineData(50u, 60u)]
    public void WarriorAndSura_GainTwoAttackForEachStrength(uint level, uint st) =>
        (PlayerEntity.AttackGrade(level, st + 1, st + 1, 0) - PlayerEntity.AttackGrade(level, st, st, 0)).Should().Be(2u);

    // https://en-wiki.metin2.gameforge.com/index.php/Experience (monsters at or below the player; above, we differ on purpose)
    [Theory]
    [InlineData(0, 100)]
    [InlineData(-1, 100)]
    [InlineData(-2, 98)]
    [InlineData(-3, 96)]
    [InlineData(-4, 94)]
    [InlineData(-5, 92)]
    [InlineData(-6, 90)]
    [InlineData(-7, 85)]
    [InlineData(-8, 80)]
    [InlineData(-9, 70)]
    [InlineData(-10, 50)]
    [InlineData(-11, 30)]
    [InlineData(-12, 20)]
    [InlineData(-13, 10)]
    [InlineData(-14, 5)]
    [InlineData(-15, 1)]
    [InlineData(-30, 1)]
    public void ExperienceOfAMonsterAtOrBelowThePlayer(int difference, int percent) =>
        ExperienceConstants.GetPercent(50, (uint)(50 + difference)).Should().Be(percent);

    // https://en-wiki.metin2.gameforge.com/index.php/Experience (a share of the level, at most 800,000; rate x1)
    [Theory]
    [InlineData(1_000_000u, 30_000u)]
    [InlineData(100_000_000u, 800_000u)]
    public void ADeathTakesAShare_AtMost800000(uint needed, uint lost) =>
        new DeathOptions().Lost(needed, needed, 100, level: 30).Should().Be(lost);

    // https://en-wiki.metin2.gameforge.com/index.php/Experience (a point a quarter, the fourth is the level);
    // https://ro-wiki.metin2.gameforge.com/index.php/Status (none after level 90)
    [Theory]
    [InlineData(1, 1, 1u)]
    [InlineData(2, 0, 3u)]
    [InlineData(90, 3, 270u)]
    [InlineData(99, 0, 270u)]
    public void StatusPoints(int level, int quarters, uint total) => StatusPointRules.Total(level, quarters).Should().Be(total);

    // https://en-wiki.metin2.gameforge.com/index.php/Rank: online outside a safe zone 1 point in 2 minutes (6 a minute while
    // negative), a murder costs 2,000 points shared by the group. The server keeps ten times the shown value.
    [Theory]
    [InlineData(2, 0, 10)]
    [InlineData(1, -10, 60)]
    public void AlignmentByTimeOnline(int minutes, int alignment, int kept) =>
        AlignmentRules.PlayTime(minutes, alignment, fasterItem: false, peaceZone: false).Should().Be(kept);

    [Theory]
    [InlineData(1, -20_000)]
    [InlineData(4, -5_000)]
    public void AlignmentOfAMurder(int members, int kept) => AlignmentRules.PartyShare(members).Should().Be(kept);

    // https://en-wiki.metin2.gameforge.com/index.php/Skill_Book (20,000 experience a read)
    // https://wiki.metin2sg.com/index.php/Books (18 to 30 hours between two books)
    [Fact]
    public void SkillBooks_CostAndWait()
    {
        var skills = new SkillsOptions();

        (skills.SkillBookNeededExperience, skills.SkillBookDelayMin, skills.SkillBookDelayMax).Should().Be((20_000, 18 * 3600, 30 * 3600));
    }

    // https://en-wiki.metin2.gameforge.com/index.php/The_training (the group of skills is chosen at level 5);
    // https://metin2-us.fandom.com/wiki/Skill_book and player guides (Master at 17 to 20 points, M1 being the 20th)
    [Fact]
    public void WhenSkillsStartAndBecomeMaster() =>
        (PlayerSkills.MINIMUM_LEVEL, (int)PlayerSkills.MINIMUM_SKILL_LEVEL_UPGRADE, (int)ESkillLevel.MASTER_M1).Should().Be((5, 17, 20));

    // https://en-wiki.metin2.gameforge.com/index.php/Skill_Book (55 successful reads of one skill from M1 to G1)
    [Fact]
    public void FiftyFiveBooksFromM1ToG1()
    {
        // ponytail: reflection on the private count; make it internal when a behaviour test needs it
        var reads = typeof(PlayerSkills).GetMethod("ReadsToLevelUp", BindingFlags.NonPublic | BindingFlags.Static)!;

        Enumerable.Range((int)ESkillLevel.MASTER_M1, ESkillLevel.GRAND_MASTER_G1 - ESkillLevel.MASTER_M1)
            .Sum(level => (long)(uint)reads.Invoke(null, [(ESkillLevel)level])!).Should().Be(55);
    }

    [Fact]
    public void PartyTimeBonus()
    {
        var rates = new RatesOptions();
        rates.PartyTimeBonusFor(TimeSpan.FromMinutes(59)).Should().Be(0);
        rates.PartyTimeBonusFor(TimeSpan.FromMinutes(60)).Should().Be(5, "once, after 60 minutes");
        rates.PartyTimeBonusFor(TimeSpan.FromHours(10)).Should().Be(5, "and it does not grow");
        new RatesOptions { PartyTimeBonusMinutes = 0 }.PartyTimeBonusFor(TimeSpan.FromHours(10)).Should().Be(0, "0 turns it off");
        new RatesOptions { PartyTimeBonusMinutes = 30, PartyTimeBonusPercent = 8 }.PartyTimeBonusFor(TimeSpan.FromMinutes(30)).Should().Be(8, "both are settings");
    }

    // https://en-wiki.metin2.gameforge.com/index.php/Metin:List (10 waves: two of one group, four of two, four of up to three)
    [Fact]
    public void MetinStoneWaves() =>
        Enumerable.Range(1, 10).Select(StoneBehaviour.SpawnsForStage).Should().Equal(1, 1, 2, 2, 2, 2, 3, 3, 3, 3);

    // https://en-wiki.metin2.gameforge.com/index.php/Upgrade_Items: the blacksmith destroys on a failure, a blessing scroll takes one level
    [Theory]
    [InlineData(false, "Destroyed")]
    [InlineData(true, "Downgraded")]
    public void AFailedUpgrade(bool blessingScroll, string outcome) =>
        Refine.Decide(blessingScroll ? RefineScrollKind.Blessing : null, success: false, hasLowerLevel: true).ToString().Should().Be(outcome);

    // https://en-wiki.metin2.gameforge.com/index.php/Magic_Stone: the upgraded item can then neither be destroyed nor downgraded
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMagicStoneKeepsTheItem(bool aLevelBelowExists) =>
        Refine.Decide(RefineScrollKind.Stone, success: false, hasLowerLevel: aLevelBelowExists).Should().Be(RefineOutcome.Unchanged);

    // https://en-wiki.metin2.gameforge.com/index.php/Guilds (level 40, 200,000 yang, a war needs 8 members)
    // https://de-wiki.metin2.gameforge.com/index.php/Gruppe (8 in a party, 30 levels from the leader at most)
    [Fact]
    public void GuildAndPartyLimits()
    {
        var guild = new GuildOptions();

        ((int)guild.CreateMinLevel, guild.CreateFee, guild.WarMinMembers).Should().Be((40, 200_000u, 8));
        (PartyData.MaxMembers, PartyRules.MaxLevelGap).Should().Be((8, 30));
    }

    // https://en-wiki.metin2.gameforge.com/index.php/Private_Shop (1,999,999,999 yang at most; 40 slots)
    [Fact]
    public void YangAndShopLimits()
    {
        YangLimit.RefusesAdding(1_999_999_998, 1).Should().BeFalse();
        YangLimit.RefusesAdding(1_999_999_999, 1).Should().BeTrue();
        MyShopBuild.MaxItems.Should().Be(40);
    }

    // https://en-wiki.metin2.gameforge.com/index.php/Horse (quests at level 25: 20 archers in 30 minutes, 100,000 yang)
    [Fact]
    public void TheFirstHorse()
    {
        var horse = new HorseOptions();

        (horse.FirstLevel, horse.FirstTestKills, horse.FirstTestMinutes, horse.FirstPrice).Should().Be((25, 20, 30, 100_000));
    }

    // https://de-wiki.metin2.gameforge.com/index.php/Angriffsgeschwindigkeit (a player's attack speed is 100 by default)
    [Fact]
    public void DefaultAttackSpeed() => PlayerConstants.DEFAULT_ATTACK_SPEED.Should().Be(100);

    // no public source: base HP, and the range one level-up draws from
    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, 600u)]
    [InlineData(EPlayerClassGendered.NINJA_FEMALE, 650u)]
    [InlineData(EPlayerClassGendered.SURA_MALE, 650u)]
    [InlineData(EPlayerClassGendered.SHAMAN_FEMALE, 700u)]
    public void HpAndSp_AtTheStartAndALevel(EPlayerClassGendered playerClass, uint startHp)
    {
        var job = Jobs().Get(playerClass);

        (job.StartHp, job.StartSp).Should().Be((startHp, 200u));
        (job.HpPerLevelMin, job.HpPerLevelMax, job.SpPerLevelMin, job.SpPerLevelMax).Should().Be((36u, 44u, 18u, 22u));
    }

    // no public source: the attack grade of each class, on foot and riding (horse level 30; half of it for the weapon sura)
    [Theory]
    [InlineData(10u, 30u, 12u, false, false, 68u)] // ninja: 20 + (120 + 24) / 3
    [InlineData(10u, 6u, 30u, false, false, 48u)] // shaman: 20 + (24 + 60) / 3
    [InlineData(10u, 30u, 30u, false, false, 80u)] // warrior and sura: 20 + 60
    [InlineData(10u, 30u, 12u, true, false, 160u)] // riding ninja: the stat part is at least 60, then all of it again
    [InlineData(10u, 30u, 30u, true, true, 120u)] // riding weapon sura: then half of it again
    public void AttackGradeByClass(uint level, uint str, uint classStat, bool mounted, bool weaponSura, uint grade) =>
        PlayerEntity.AttackGrade(level, str, classStat, 0, mounted, 30, weaponSura).Should().Be(grade);

    // no public source: level + 0.8 x VIT (cut down) without armour
    [Theory]
    [InlineData(1, 4, 4u)]
    [InlineData(50, 33, 76u)]
    public void DefenceWithoutArmour(byte level, byte vit, uint defence)
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var player = world.Players[0];
        player.SetPoint(EPoint.LEVEL, level);
        player.AddPoint(EPoint.HT, vit - player.Player.Ht);
        // the value is worked out when the equipment changes or at load, not at a level-up: asked for here as a load would
        typeof(PlayerEntity).GetMethod("RecalculateEquipmentBonus", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(player, null);

        player.GetPoint(EPoint.DEFENCE_GRADE).Should().Be(defence);
    }

    // no public source: (A + 210) / 300 - 0.3 x (2E + 5) / (E + 95); A and E = min(90, (4 DEX + 2 x attacker level) / 6), cut down
    [Theory]
    [InlineData(1, 6, 6, 0.6739)] // A = E = 4: 214/300 - 0.3 x 13/99
    [InlineData(90, 90, 90, 0.7)] // A = E = 90: 1 - 0.3 x 185/185
    public void HitRate(byte level, byte dex, byte victimDex, double rate)
    {
        using var world = new TickWorld(mobs: 0, players: 2);
        var (attacker, victim) = (world.Players[0], world.Players[1]);
        attacker.Player.Level = level;
        attacker.Player.Dx = dex;
        victim.Player.Dx = victimDex;

        attacker.AttackRating(victim).Should().BeApproximately(rate, 0.0001);
    }

    // no public source: numbers of one line each
    [Fact]
    public void OtherConfirmedNumbers()
    {
        StatValCommand.StatMax.Should().Be(90u);
        (Entity.PLAYER_ATTACK_SPEED_LIMIT, Entity.PLAYER_MOVEMENT_SPEED_LIMIT, Entity.MONSTER_SPEED_LIMIT).Should().Be((170, 200, 250));
        Potions.PercentPerSecond.Should().Be(7);
        (PartyExperience.Range, PartyExperience.CapDivisor).Should().Be((5000, 10));
        (new DropOptions().OwnershipSeconds, GroundItem.Lifetime).Should().Be((30, TimeSpan.FromMinutes(5)));
        ((int)Inventory.MaxStack, new PvpOptions().MarkSeconds, new RestartOptions().TownSeconds).Should().Be((200, 30, 7));
        (new RestartOptions().ProtectSeconds, PlayerConstants.RESPAWN_HEALTH).Should().Be((5, 50u));
        (new SkillsOptions().CrushStunSeconds, new SkillsOptions().CrushSlideLength, new SkillsOptions().SlowPoints).Should().Be((4, 200, 30));
    }

    /// <summary>The count table of the parity page is the count of its rows by state (it was counted by hand and slipped)</summary>
    [Fact]
    public void TheParityPage_CountTable_IsTheCountOfItsRows()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "qa", "classic-parity.md"))) dir = dir.Parent;
        dir.Should().NotBeNull("the page is found from the test's folder");
        var page = File.ReadAllText(Path.Combine(dir!.FullName, "docs", "qa", "classic-parity.md")).Replace("\r\n", "\n");
        var table = page.IndexOf("## Count by state", StringComparison.Ordinal);
        table.Should().BeGreaterThan(0);

        string[] states = ["PROVEN", "CONFIRMED", "TESTED", "DIFFERENT ON PURPOSE", "WRONG", "MISSING", "UNKNOWN"];
        var counted = states.ToDictionary(x => x, _ => 0);
        foreach (var line in page[..table].Split('\n').Where(x => x.StartsWith('|')))
        {
            var cells = line.Trim().Trim('|').Split('|').Select(x => x.Trim()).ToArray();
            if (cells.Length < 5) continue; // the legend of the states has two columns
            var state = states.FirstOrDefault(x => cells[^1] == x || cells[^1].StartsWith(x + " ", StringComparison.Ordinal));
            if (state is not null) counted[state]++;
        }

        var shown = new Dictionary<string, int>();
        foreach (var line in page[table..].Split('\n').Skip(1).TakeWhile(x => !x.StartsWith("##", StringComparison.Ordinal)))
        {
            var cells = line.Trim().Trim('|').Split('|').Select(x => x.Trim()).ToArray();
            if (cells.Length == 2 && int.TryParse(cells[1], out var n)) shown[cells[0]] = n;
        }

        shown.Remove("All", out var all).Should().BeTrue();
        shown.Should().BeEquivalentTo(counted, "the table says what the rows say");
        all.Should().Be(counted.Values.Sum());
    }
}
