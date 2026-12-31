using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// Two players of two kingdoms: the victim takes a ward with its manual and book, the attacker a boost, each changes the hit by its share; both stay over a
/// relog, and the removing scroll gives back the points
/// </summary>
public sealed class WardAndBoostTests
{
    private const uint WardManual = TestServer.PlainMaterial, BoostManual = TestServer.UselessItem, WardBook = TestServer.Diamond,
        StonePlus = TestServer.CopperOre, Scroll = TestServer.JadeOre;

    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    /// <summary>The option is off (the default) and both players hold a ward and a boost at P: the hit is that of two players with no such rows</summary>
    [Fact]
    public async Task WithTheOptionOff_RowsAtP_ChangeNoHitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (attacker, victim, a, v) = await TwoAsync(server, ct);
        await using var _a = attacker;
        await using var _v = victim;
        await FoesAsync(server, attacker, a, v, ct);
        var plain = await HitAsync(server, attacker, a, v, ct);

        await server.OnTheTickAsync(() =>
        {
            foreach (var player in (PlayerEntity[])[a, v])
            {
                var skills = (PlayerSkills)player.Skills;
                foreach (var id in (ESkill[])[ESkill.WARD_FINGER_STRIKE, ESkill.BOOST_FINGER_STRIKE])
                {
                    skills.Grant(id);
                    skills.SetLevel(id, ESkillLevel.PERFECT_MASTER_P);
                }
            }
        });

        (await HitAsync(server, attacker, a, v, ct)).Should().Be(plain).And.BePositive();
    }

    /// <summary>The command players use: it raises only a held one, with a point, with the option on</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SkillUp_RaisesOnlyAHeldOne_WithAPointAndTheOptionOnAsync(bool option)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Skills.WardAndBoost.Enabled = option };
        await server.InitializeAsync();
        var (bot, victim, a, _) = await TwoAsync(server, ct);
        await using var _b = bot;
        await using var _v = victim;
        await server.OnTheTickAsync(() =>
        {
            ((PlayerSkills)a.Skills).Grant(ESkill.WARD_AMBUSH);
            a.SetPoint(EPoint.SKILL, 1);
        });

        async Task TypeAsync(ESkill id)
        {
            await bot.ChatAsync("/skillup " + (int)id, ct);
            var echo = bot.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("done " + (int)id, StringComparison.Ordinal), Timeout, ct);
            await bot.ChatAsync("done " + (int)id, ct); // packets are handled in order: the command is over when this comes back
            await echo;
        }

        await TypeAsync(ESkill.WARD_FIRE_ARROW); // not held: no manual, no level
        await TypeAsync(ESkill.WARD_AMBUSH);
        await TypeAsync(ESkill.WARD_AMBUSH); // no point left

        await server.OnTheTickAsync(() =>
        {
            a.Skills[ESkill.WARD_FIRE_ARROW].Should().BeNull();
            a.Skills[ESkill.WARD_AMBUSH]!.Level.Should().Be((ESkillLevel)(option ? 2 : 1));
            a.GetPoint(EPoint.SKILL).Should().Be(option ? 0u : 1u);
        });
    }

    [Fact]
    public async Task WhileASkillResetIsBeingWritten_AManualAndAPathChangeAreRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            GameSettings = o => (o.Skills.WardAndBoost.Enabled, o.Skills.WardAndBoost.BoostManualId) = (true, BoostManual)
        };
        await server.InitializeAsync();
        var (bot, victim, a, _) = await TwoAsync(server, ct);
        await using var _b = bot;
        await using var _v = victim;
        await server.OnTheTickAsync(() =>
        {
            var skills = (PlayerSkills)a.Skills;
            skills.Grant(ESkill.WARD_AMBUSH);
            skills.SetLevel(ESkill.WARD_AMBUSH, ESkillLevel.PERFECT_MASTER_P);
        });
        var document = await server.GiveItemAsync(a, TestServer.SkillResetDocument);
        var manual = await server.GiveItemAsync(a, BoostManual);
        Task reset = Task.CompletedTask;

        await server.OnTheTickAsync(() =>
        {
            reset = a.ResetSkillWithAsync(document, ESkill.FINGER_STRIKE);
            a.SkillResetInFlight.Should().BeTrue();
            a.AskWardAndBoost(manual);
            a.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);

            a.Player.SkillGroup.Should().Be(ESkillGroup.BRANCH_A);
            a.Skills[ESkill.BOOST_FINGER_STRIKE].Should().BeNull();
            a.Skills[ESkill.WARD_AMBUSH]!.Level.Should().Be(ESkillLevel.PERFECT_MASTER_P);
        });
        await server.WaitOnTheTickAsync(() => reset.IsCompleted && !a.SkillResetInFlight, "the reset is written", ct);
        await server.OnTheTickAsync(() => a.Inventory.Items.Should().Contain(manual));
    }

    /// <summary>A sura with the finger strike at 17 and a warrior with health to spare, both of path A</summary>
    private static async Task<(HeadlessClient A, HeadlessClient V, PlayerEntity PlayerA, PlayerEntity PlayerV)> TwoAsync(TestServer server,
        CancellationToken ct)
    {
        var (a, _) = await server.EnterGameAsync("boosta", "Boosta", ct);
        var (v, _) = await server.EnterGameAsync("warda", "Warda", ct, EPlayerClassGendered.WARRIOR_MALE);
        var pa = (PlayerEntity)server.Player("Boosta");
        var pv = (PlayerEntity)server.Player("Warda");
        await server.OnTheTickAsync(() =>
        {
            pa.SetPoint(EPoint.LEVEL, 30);
            pa.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            pa.Skills.SetLevel(ESkill.FINGER_STRIKE, ESkillLevel.NORMAL17);
            pv.SetPoint(EPoint.LEVEL, 30);
            pv.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            pv.AddAffect(300, Pallasite.API.Game.Types.Items.EApplyType.MAX_HP, 100_000, 0, 0, 0);
        });
        return (a, v, pa, pv);
    }

    [Fact]
    public async Task AWardAndABoost_ChangeAPlayersSkillHit_StayOverARelog_AndAreRemovedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            GameSettings = o =>
            {
                var w = o.Skills.WardAndBoost;
                (w.Enabled, w.WardManualId, w.BoostManualId, w.WardBookId, w.SoulStonePlusId, w.RemovingScrollId) =
                    (true, WardManual, BoostManual, WardBook, StonePlus, Scroll);
            }
        };
        await server.InitializeAsync();
        var (attacker, _) = await server.EnterGameAsync("boosta", "Boosta", ct);
        var (victim, _) = await server.EnterGameAsync("warda", "Warda", ct, EPlayerClassGendered.WARRIOR_MALE);
        var a = (PlayerEntity)server.Player("Boosta");
        var v = (PlayerEntity)server.Player("Warda");
        await RefusedAsync(server, attacker, a, WardManual, Texts.Skills.WardNoPath, ct);
        await server.OnTheTickAsync(() =>
        {
            a.SetPoint(EPoint.LEVEL, 30);
            a.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            a.Skills.SetLevel(ESkill.FINGER_STRIKE, ESkillLevel.NORMAL17);
            v.SetPoint(EPoint.LEVEL, 30);
            v.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            v.AddAffect(300, Pallasite.API.Game.Types.Items.EApplyType.MAX_HP, 100_000, 0, 0, 0);
        });
        await FoesAsync(server, attacker, a, v, ct);

        var plain = await HitAsync(server, attacker, a, v, ct);

        // the ward: the manual asks which of the eight, the book takes it to level 2
        var manual = await server.GiveItemAsync(v, WardManual);
        await UseAsync(victim, manual, ct);
        (await victim.ReadQuestAsync(Timeout, ct)).Choices.Should().HaveCount(9, "eight skills, and close");
        await victim.AnswerQuestAsync(4, ct); // the finger strike's
        await server.WaitOnTheTickAsync(() => v.Skills[ESkill.WARD_FINGER_STRIKE]?.Level == (ESkillLevel)1, "the ward", ct);
        await server.WaitOnTheTickAsync(() => !v.Inventory.Items.Contains(manual), "the manual is used up", ct);

        await server.OnTheTickAsync(() => v.AddAffect(PlayerSkills.BookReadBonusAffect, Pallasite.API.Game.Types.Items.EApplyType.NONE, 0, 0, 600, 0, evenIfZero: true));
        await server.OnTheTickAsync(() => v.Player.Experience = 30_000);
        await UseAsync(victim, await server.GiveItemAsync(v, WardBook), ct);
        await server.WaitOnTheTickAsync(() => v.Skills[ESkill.WARD_FINGER_STRIKE]!.Level == (ESkillLevel)2, "the book teaches below master", ct);

        // refused: a second ward, a boost before the ward is at P, a soul stone plus below grand master. Nothing is used up
        await RefusedAsync(server, victim, v, WardManual, Texts.Skills.WardAlready, ct);
        await RefusedAsync(server, victim, v, BoostManual, Texts.Skills.WardFirst, ct);
        await RefusedAsync(server, victim, v, StonePlus, Texts.Skills.WardNothingToTrain, ct);

        // the Soul Stone+: from G1, it asks, takes alignment and, after enough tries, gives a grade
        await server.OnTheTickAsync(() =>
        {
            v.Skills.SetLevel(ESkill.WARD_FINGER_STRIKE, ESkillLevel.GRAND_MASTER_G1);
            ((Pallasite.API.Game.Skills.Skill)v.Skills[ESkill.WARD_FINGER_STRIKE]!).GrandMasterReads = 100; // past the most reads of a grade
        });
        await server.OnTheTickAsync(() => v.AddAlignment(-200_000));
        await RefusedAsync(server, victim, v, StonePlus, Texts.Skills.WardAlignment, ct);
        await server.OnTheTickAsync(() => v.AddAlignment(200_000));
        var alignment = v.Alignment;
        var stone = await server.GiveItemAsync(v, StonePlus);
        await UseAsync(victim, stone, ct);
        await victim.ReadQuestAsync(Timeout, ct);
        await victim.AnswerQuestAsync(0, ct);
        await server.WaitOnTheTickAsync(() => v.Skills[ESkill.WARD_FINGER_STRIKE]!.Level == ESkillLevel.GRAND_MASTER_G1 + 1, "a grade up", ct);
        await server.WaitOnTheTickAsync(() => !v.Inventory.Items.Contains(stone), "the stone is used up", ct);
        v.Alignment.Should().BeLessThan(alignment);
        await RefusedAsync(server, victim, v, StonePlus, Texts.Skills.WardNotReady, ct);

        // the boost: the attacker's ward at P, then the manual gives the one of his path
        await server.OnTheTickAsync(() =>
        {
            var skills = (PlayerSkills)a.Skills;
            skills.Grant(ESkill.WARD_AMBUSH);
            skills.SetLevel(ESkill.WARD_AMBUSH, ESkillLevel.PERFECT_MASTER_P);
        });
        await UseAsync(attacker, await server.GiveItemAsync(a, BoostManual), ct);
        await server.WaitOnTheTickAsync(() => a.Skills[ESkill.BOOST_FINGER_STRIKE]?.Level == (ESkillLevel)1, "the boost", ct);
        await RefusedAsync(server, attacker, a, BoostManual, Texts.Skills.WardAlready, ct);
        await server.OnTheTickAsync(() =>
        {
            // one point into the ward, to be given back by the scroll after the relog
            v.Skills.SetLevel(ESkill.WARD_FINGER_STRIKE, (ESkillLevel)1);
            v.SetPoint(EPoint.SKILL, 1);
            v.Skills.SkillUp(ESkill.WARD_FINGER_STRIKE);
            a.Skills.SetLevel(ESkill.BOOST_FINGER_STRIKE, ESkillLevel.PERFECT_MASTER_P);
            v.Skills.SetLevel(ESkill.WARD_FINGER_STRIKE, ESkillLevel.PERFECT_MASTER_P);
        });

        var both = await HitAsync(server, attacker, a, v, ct);
        both.Should().Be(WardAndBoost.Damage(plain, 40, 20, 40, 30));
        both.Should().BeLessThan(plain);

        await attacker.DisposeAsync();
        await victim.DisposeAsync();
        var (attacker2, _) = await server.EnterGameAsync("boosta", "Boosta", ct);
        var (victim2, _) = await server.EnterGameAsync("warda", "Warda", ct, EPlayerClassGendered.WARRIOR_MALE);
        await using var _a = attacker2;
        await using var _v = victim2;
        a = (PlayerEntity)server.Player("Boosta");
        v = (PlayerEntity)server.Player("Warda");
        await server.OnTheTickAsync(() => v.AddAffect(301, Pallasite.API.Game.Types.Items.EApplyType.MAX_HP, 100_000, 0, 0, 0));
        await FoesAsync(server, attacker2, a, v, ct);
        (await HitAsync(server, attacker2, a, v, ct)).Should().Be(both, "both are still there");

        // the removing scroll: one point put in comes back, the manual's level does not
        var scroll = await server.GiveItemAsync(v, Scroll);
        await UseAsync(victim2, scroll, ct);
        await victim2.ReadQuestAsync(Timeout, ct);
        await victim2.AnswerQuestAsync(0, ct);
        await server.WaitOnTheTickAsync(() => v.GetPoint(EPoint.SKILL) == 1 && v.Skills[ESkill.WARD_FINGER_STRIKE]!.Level == ESkillLevel.UNLEARNED,
            "removed, the point is back", ct);
        await server.WaitOnTheTickAsync(() => !v.Inventory.Items.Contains(scroll), "the scroll is used up", ct);
        (await HitAsync(server, attacker2, a, v, ct)).Should().Be(WardAndBoost.Damage(plain, 40, 20, 0, 30), "the boost alone");
        await RefusedAsync(server, victim2, v, Scroll, Texts.Skills.WardNothingToRemove, ct);
    }

    /// <summary>Two kingdoms: they may hit each other with no duel (a second duel of the pair would have to wait)</summary>
    private static async Task FoesAsync(TestServer server, HeadlessClient bot, PlayerEntity a, PlayerEntity v, CancellationToken ct)
    {
        await bot.WaitForAsync<SpawnCharacter>(c => c.Vid == v.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            a.Empire = a.Player.Empire = EEmpire.SHINSOO;
            v.Empire = v.Player.Empire = EEmpire.JINNO;
        });
    }

    /// <summary>One finger strike on the victim, at full health; what it took</summary>
    private static async Task<int> HitAsync(TestServer server, HeadlessClient bot, PlayerEntity a, PlayerEntity v, CancellationToken ct)
    {
        await server.OnTheTickAsync(() =>
        {
            a.Mana = a.GetPoint(EPoint.MAX_SP);
            v.Health = v.GetPoint(EPoint.MAX_HP);
        });
        var hit = bot.WaitForAsync<DamageInfo>(d => d.Vid == v.Vid, Timeout, ct);
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.FINGER_STRIKE, TargetVid = (int)v.Vid }, ct);
        await bot.SendAsync(new Attack { Vid = v.Vid, SkillMotion = ESkill.FINGER_STRIKE }, ct);
        return (await hit).Damage;
    }

    private static Task UseAsync(HeadlessClient bot, ItemInstance item, CancellationToken ct) =>
        bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct);

    private static async Task RefusedAsync(TestServer server, HeadlessClient bot, PlayerEntity player, uint vnum, Pallasite.API.Text why,
        CancellationToken ct)
    {
        var item = await server.GiveItemAsync(player, vnum);
        var said = bot.WaitForAsync<ChatOutcoming>(m => m.Message == why.Format(Pallasite.API.Language.Pt), Timeout, ct);
        await UseAsync(bot, item, ct);
        await said;
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(item));
    }
}
