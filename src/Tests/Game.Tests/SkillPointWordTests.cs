using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>The words a skill table uses for what a skill changes: each one is a bonus the server reads, and one it does not know is said</summary>
public sealed class SkillPointWordTests
{
    // 32 is only a vehicle for the words: a skill of the ninja, made a plain buff, 20 for a minute, with the point in the word under test
    private static string Row(string word, string flag = "", string second = "NONE") =>
        $"32\tFastAttack\t1\t1\t40\t0\t{word}\t20\t0\t60\t0\t0\t20\t0\t\t{flag}\t{second}\t20\t60\t\t0\t0\tNORMAL\t1\t1\t1000\t0\n";

    public static TheoryData<string, EApplyType> Words => new()
    {
        { "ATT_GRADE", EApplyType.ATT_GRADE_BONUS },
        { "ATT_SPEED", EApplyType.ATTACK_SPEED },
        { "CRITICAL", EApplyType.CRITICAL_PCT },
        { "CASTING_SPEED", EApplyType.CAST_SPEED },
        { "RESIST_NORMAL", EApplyType.NORMAL_HIT_DEFEND_BONUS },
        { "HIT_HP_RECOVER", EApplyType.SKILL_HIT_HP },
        { "HIT_SP_RECOVER", EApplyType.SKILL_HIT_SP },
        { "MANASHIELD", EApplyType.MANASHIELD },
        { "MOV_SPEED", EApplyType.MOV_SPEED },
        { "att_grade", EApplyType.ATT_GRADE_BONUS },
        { "RESIST_FIRE", EApplyType.RESIST_FIRE },
    };

    private sealed class Lines : ILoggerProvider, ILogger
    {
        public List<string> Warnings { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) Warnings.Add(formatter(state, exception));
        }
    }

    private static async Task<(SkillData Skill, List<string> Warnings)> ParseAsync(string row)
    {
        var root = Directory.CreateTempSubdirectory("qc-skillwords-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "skilltable.txt"), row, TestContext.Current.CancellationToken);
            using var files = new PhysicalFileProvider(root.FullName);
            using var lines = new Lines();
            using var logs = LoggerFactory.Create(b => b.AddProvider(lines));
            var skills = await new ParserService(logs, files).GetSkillsAsync("skilltable.txt", TestContext.Current.CancellationToken);
            return (skills.Single(), lines.Warnings);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [MemberData(nameof(Words))]
    public async Task TheWord_IsTheBonusTheServerReads_InBothColumnsAsync(string word, EApplyType expected)
    {
        var (skill, warnings) = await ParseAsync(Row(word, second: word));

        (skill.PointOnType, skill.PointOnType2).Should().Be((expected, expected));
        warnings.Should().BeEmpty();
    }

    [Theory]
    [InlineData("NONE")]
    [InlineData("")]
    [InlineData("HP")]
    [InlineData("SP")]
    public async Task APlainWord_ChangesNoBonus_AndIsNotWarnedAboutAsync(string word)
    {
        var (skill, warnings) = await ParseAsync(Row(word));

        skill.PointOnType.Should().Be(EApplyType.NONE);
        warnings.Should().BeEmpty();
    }

    [Theory]
    [InlineData("ATT_GRAD")]
    [InlineData("99")]
    public async Task AWordTheServerDoesNotKnow_IsWarnedAboutWithTheSkillAndTheWord_AndChangesNothingAsync(string word)
    {
        var (skill, warnings) = await ParseAsync(Row(word, second: word));

        (skill.PointOnType, skill.PointOnType2).Should().Be((EApplyType.NONE, EApplyType.NONE));
        warnings.Should().HaveCount(2, "one for each column, not one for the file");
        warnings.Should().OnlyContain(w => w.Contains("Skill 32 ", StringComparison.Ordinal) && w.Contains(word, StringComparison.Ordinal));
    }

    // one world for all the casts: each start of a world with a buff on the player waits for the write queue to give up on a player with no row
    [Fact]
    public async Task ABuff_WithEachWord_GivesThePlayerWhatTheTableSays_OnceAsync()
    {
        var root = Directory.CreateTempSubdirectory("qc-skillwords-");
        try
        {
            var file = Path.Combine(root.FullName, "skilltable.txt");
            await File.WriteAllTextAsync(file, Row("NONE"), TestContext.Current.CancellationToken);
            using var files = new PhysicalFileProvider(root.FullName);
            using var world = new TickWorld(mobs: 0, players: 1, data: files, firstPlayerId: 1000);
            var skills = (SkillManager)world.Get<ISkillManager>();
            await skills.LoadAsync(TestContext.Current.CancellationToken);
            var player = world.Players[0];
            player.SetPoint(Pallasite.API.Game.Types.Entities.EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.FAST_ATTACK, ESkillLevel.NORMAL17);
            player.Mana = 500;

            foreach (var row in Words)
            {
                var (word, apply) = row.Data;
                await File.WriteAllTextAsync(file, Row(word), TestContext.Current.CancellationToken);
                await skills.ReloadAsync(TestContext.Current.CancellationToken);
                player.RemoveAffects((uint)ESkill.FAST_ATTACK);
                var before = player.GetAffectBonus(apply);

                player.Skills.UseActiveSkill(ESkill.FAST_ATTACK).Should().BeTrue(word);

                player.HasAffect((uint)ESkill.FAST_ATTACK).Should().BeTrue(word);
                (player.GetAffectBonus(apply) - before).Should().Be(20, "{0}: what the table gives is on the player, once", word);
            }

            // a flag and no point: the affect only says it is on
            await File.WriteAllTextAsync(file, Row("NONE", flag: "EUNHYUNG"), TestContext.Current.CancellationToken);
            await skills.ReloadAsync(TestContext.Current.CancellationToken);
            player.RemoveAffects((uint)ESkill.FAST_ATTACK);
            (player.AffectFlags & (ulong)EAffectFlags.EUNHYUNG).Should().Be(0);

            player.Skills.UseActiveSkill(ESkill.FAST_ATTACK).Should().BeTrue();

            (player.AffectFlags & (ulong)EAffectFlags.EUNHYUNG).Should().NotBe(0);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
