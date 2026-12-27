using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Buffs whose table words are older names of a bonus, and a buff that is only a flag, cast the way the client asks</summary>
public sealed class SkillPointNamesTests(TestServer server) : IClassFixture<TestServer>
{
    private async Task<(HeadlessClient Bot, PlayerEntity Player)> CasterAsync(string name, EPlayerClassGendered race,
        ESkillGroup group, ESkill skill, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, race);
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(group);
            player.Skills.SetLevel(skill, ESkillLevel.NORMAL17);
        });
        return (bot, player);
    }

    private static async Task CastAsync(HeadlessClient bot, ESkill skill, CancellationToken ct)
    {
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = 0 }, ct);
        await bot.SyncAsync(ct);
    }

    [Fact]
    public async Task AuraOfTheSword_RaisesTheAttackGradeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player) = await CasterAsync("Aura", EPlayerClassGendered.WARRIOR_MALE, ESkillGroup.BRANCH_A, ESkill.AURA_OF_THE_SWORD, ct);
        await using var _ = bot;
        await server.OnTheTickAsync(() => player.GetAffectBonus(EApplyType.ATT_GRADE_BONUS).Should().Be(0));

        await CastAsync(bot, ESkill.AURA_OF_THE_SWORD, ct);

        await server.OnTheTickAsync(() => player.HasAffect((uint)ESkill.AURA_OF_THE_SWORD).Should().BeTrue());
        await server.OnTheTickAsync(() => player.GetAffectBonus(EApplyType.ATT_GRADE_BONUS).Should().Be(30, "the table's ATT_GRADE is the attack grade bonus"));
    }

    [Fact]
    public async Task Blessing_LessensThePlainHitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player) = await CasterAsync("Bencao", EPlayerClassGendered.SHAMAN_MALE, ESkillGroup.BRANCH_A, ESkill.BLESSING, ct);
        await using var _ = bot;

        await CastAsync(bot, ESkill.BLESSING, ct);

        await server.OnTheTickAsync(() => player.HasAffect((uint)ESkill.BLESSING).Should().BeTrue());
        await server.OnTheTickAsync(() => player.GetPoint(EPoint.NORMAL_HIT_DEFEND_BONUS).Should().Be(12, "the table's RESIST_NORMAL is the defence against plain hits"));
    }

    [Fact]
    public async Task Stealth_PutsItsFlagOnThePlayerForItsTimeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player) = await CasterAsync("Sombra", EPlayerClassGendered.NINJA_MALE, ESkillGroup.BRANCH_A, ESkill.STEALTH, ct);
        await using var _ = bot;
        (player.AffectFlags & (ulong)EAffectFlags.EUNHYUNG).Should().Be(0);

        await CastAsync(bot, ESkill.STEALTH, ct);

        await server.OnTheTickAsync(() => player.HasAffect((uint)ESkill.STEALTH).Should().BeTrue("a skill with a flag and no point still puts its affect"));
        (player.AffectFlags & (ulong)EAffectFlags.EUNHYUNG).Should().NotBe(0, "the others see the player hidden");
        await server.OnTheTickAsync(() => player.RemoveGoodAffects());
        await server.OnTheTickAsync(() => player.HasAffect((uint)ESkill.STEALTH).Should().BeFalse("a dispel takes it off as it does the other buffs"));
    }

    [Fact]
    public async Task Stealth_EndsWithAnOffensiveSkill_AndWhoIsAroundIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player) = await CasterAsync("Espreita", EPlayerClassGendered.NINJA_MALE, ESkillGroup.BRANCH_A, ESkill.STEALTH, ct);
        await using var _ = bot;
        await server.OnTheTickAsync(() => player.Skills.SetLevel(ESkill.FAST_ATTACK, ESkillLevel.NORMAL17));
        var (viewer, _) = await server.EnterGameAsync("olheiro2", "Olheiro2", ct);
        await using var __ = viewer;
        await viewer.WaitForAsync<SpawnCharacter>(s => s.Vid == player.Vid, HeadlessClient.DefaultTimeout, ct);
        const ulong flag = (ulong)EAffectFlags.EUNHYUNG;

        await CastAsync(bot, ESkill.STEALTH, ct);
        await viewer.WaitForAsync<RemoveCharacter>(r => r.Vid == player.Vid, HeadlessClient.DefaultTimeout, ct); // one who may not see him loses him

        await CastAsync(bot, ESkill.FAST_ATTACK, ct);

        await server.OnTheTickAsync(() => player.HasAffect((uint)ESkill.STEALTH).Should().BeFalse("his own attack shows him"));
        var shown = await viewer.WaitForAsync<SpawnCharacter>(s => s.Vid == player.Vid, HeadlessClient.DefaultTimeout, ct);
        (shown.Affects & flag).Should().Be(0, "he comes as a player who arrives, with no flag");
    }
}
