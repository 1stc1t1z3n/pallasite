using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Microsoft.Extensions.Options;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

/// <summary>
/// Motion files written with spaces or with tabs, and any run of both, read the same: a key followed by a tab lost its
/// first number, and the monster then had no speed and jumped from place to place
/// </summary>
public sealed class MotionFileTests : IDisposable
{
    private const uint Dog = 101;
    private readonly string _root = Directory.CreateTempSubdirectory("qc-motion-files-").FullName;

    [Theory]
    [InlineData("Accumulation 1.5 -150.0 0.25")]
    [InlineData("Accumulation\t1.5 -150.0 0.25")]
    [InlineData("Accumulation\t\t1.5\t-150.0  \t0.25")]
    [InlineData("  Accumulation \t 1.5 \t -150.0 0.25  ")]
    public async Task Accumulation_AnyRunOfSpacesAndTabs_KeepsItsThreeNumbersAsync(string line)
    {
        Write("monster/dog/motlist.txt", "GENERAL RUN run.msa 0\n");
        Write("monster/dog/run.msa", $"ScriptType\tMotionData\nMotionDuration\t0.5\n{line}\n");

        var (animations, log) = await LoadAsync();

        var run = animations.GetAnimation(Dog, AnimationType.RUN, AnimationSubType.GENERAL);
        run.Should().NotBeNull();
        run!.MotionDuration.Should().Be(0.5f);
        (run.AccumulationX, run.AccumulationY, run.AccumulationZ).Should().Be((1.5f, -150f, 0.25f));
        log.Messages.Should().NotContain(m => m.Contains("without a usable speed"));
    }

    [Theory]
    [InlineData("GENERAL RUN run.msa 0")]
    [InlineData("GENERAL\tRUN\trun.msa\t0")]
    [InlineData("GENERAL\t\tRUN \t run.msa\t\t0")]
    public async Task MotionList_AnyRunOfSpacesAndTabs_FindsTheMotionAsync(string line)
    {
        Write("monster/dog/motlist.txt", line + "\n");
        Write("monster/dog/run.msa", "ScriptType MotionData\nMotionDuration 0.5\nAccumulation 0 -150 0\n");

        var (animations, _) = await LoadAsync();

        animations.GetAnimation(Dog, AnimationType.RUN, AnimationSubType.GENERAL).Should().NotBeNull();
    }

    [Fact]
    public async Task MotionsWithoutAUsableSpeed_AreCountedInOneLineAsync()
    {
        Write("monster/dog/motlist.txt", "GENERAL RUN run.msa 0\nGENERAL WALK walk.msa 0\n");
        Write("monster/dog/run.msa", "ScriptType MotionData\nMotionDuration 0.5\nAccumulation 0 0 0\n"); // no speed
        Write("monster/dog/walk.msa", "ScriptType MotionData\nMotionDuration 0.5\nAccumulation 0 -150\n"); // two numbers

        var (_, log) = await LoadAsync();

        log.Messages.Where(m => m.Contains("without a usable speed")).Should().ContainSingle()
            .Which.Should().StartWith("2 movement motions");
    }

    /// <summary>The attack motions: their mean length, weighted by the 4th column (the client's pick)</summary>
    [Fact]
    public async Task AttackMotions_TheirLengthsWeightedByTheList_AreTheAttackAsync()
    {
        Write("monster/dog/motlist.txt",
            "GENERAL NORMAL_ATTACK a.msa 75\nGENERAL\tNORMAL_ATTACK1\tb.msa\t25\nGENERAL SPECIAL c.msa 100\n");
        Write("monster/dog/a.msa", "ScriptType MotionData\nMotionDuration 1.0\n");
        Write("monster/dog/b.msa", "ScriptType MotionData\nMotionDuration\t2.0\n");
        Write("monster/dog/c.msa", "ScriptType MotionData\nMotionDuration 9.0\n"); // a skill: not the normal hit

        var (animations, log) = await LoadAsync();

        animations.GetAnimation(Dog, AnimationType.ATTACK, AnimationSubType.GENERAL)!.MotionDuration
            .Should().BeApproximately(1.25f, 1e-6f);
        log.Messages.Should().NotContain(m => m.Contains("attack motion"));
    }

    [Fact]
    public async Task MonstersWithoutAUsableAttackMotion_AreCountedInOneLineAsync()
    {
        // no duration, and a weight of 0: the dog has none, and hits every 2 s
        Write("monster/dog/motlist.txt", "GENERAL NORMAL_ATTACK a.msa 50\nGENERAL NORMAL_ATTACK1 b.msa 0\n");
        Write("monster/dog/a.msa", "ScriptType MotionData\n");
        Write("monster/dog/b.msa", "ScriptType MotionData\nMotionDuration 1.0\n");

        var (animations, log) = await LoadAsync();

        animations.GetAnimation(Dog, AnimationType.ATTACK, AnimationSubType.GENERAL).Should().BeNull();
        log.Messages.Where(m => m.Contains("without a usable attack motion")).Should().ContainSingle()
            .Which.Should().StartWith("1 monsters");
    }

    [Fact]
    public async Task TimesBetweenHitsOutOfBounds_AreCountedInOneLineAsync()
    {
        Write("monster/dog/motlist.txt", "GENERAL NORMAL_ATTACK a.msa 100\n");
        Write("monster/dog/a.msa", "ScriptType MotionData\nMotionDuration 0.1\n"); // 0.1 s at speed 100

        var (_, log) = await LoadAsync(attackSpeed: 100);

        log.Messages.Where(m => m.Contains("time between hits")).Should().ContainSingle()
            .Which.Should().StartWith("1 monsters");
    }

    private const string SpecialMotion = "ScriptType MotionData\nMotionDuration 1.5\nGroup Event00\n{\nMotionEventType 4\nStartingTime 0.864\n}\n";

    [Fact]
    public async Task TheBlowOfASkill_IsReadOnlyWithTheSkillsOnAsync()
    {
        Write("monster/dog/motlist.txt", "GENERAL SPECIAL s.msa 0\n");
        Write("monster/dog/s.msa", SpecialMotion);

        (await LoadAsync(skills: true)).Animations.GetSpecialBlow(Dog, 0).Should().Be(TimeSpan.FromSeconds(0.864));
        (await LoadAsync(skills: false)).Animations.GetSpecialBlow(Dog, 0).Should().BeNull("the motion file is not even read with the skills off");
    }

    [Fact]
    public async Task AnAbsurdBlowTime_IsKeptAnHour_NotAnExceptionAtTheLoadAsync()
    {
        Write("monster/dog/motlist.txt", "GENERAL SPECIAL s.msa 0\n");
        Write("monster/dog/s.msa", SpecialMotion.Replace("0.864", "1e15"));

        (await LoadAsync(skills: true)).Animations.GetSpecialBlow(Dog, 0).Should().Be(TimeSpan.FromHours(1));
    }

    [Fact]
    public async Task ABadMotionFile_CannotStopTheLoadWithTheSkillsOffAsync()
    {
        Write("monster/dog/motlist.txt", "GENERAL SPECIAL s.msa 0\n");
        Directory.CreateDirectory(Path.Combine(_root, "monster/dog/s.msa")); // a folder where the motion should be: reading it throws

        var (animations, _) = await LoadAsync(skills: false);

        animations.GetSpecialBlow(Dog, 0).Should().BeNull();
    }

    private async Task<(AnimationManager Animations, ListLogger<AnimationManager> Log)> LoadAsync(short attackSpeed = 0, bool skills = false)
    {
        using var files = new PhysicalFileProvider(_root);
        var monsters = Substitute.For<IMonsterManager>();
        monsters.GetMonsters().Returns([new MonsterData { Id = Dog, Folder = "dog", TranslatedName = "Dog", AttackSpeed = attackSpeed, Skills = [new MonsterSkillData { Id = 900, Level = 27 }, new(), new(), new(), new()] }]);
        var log = new ListLogger<AnimationManager>();
        var animations = new AnimationManager(monsters, log, new StructuredFileProvider(files), files, Options.Create(new GameOptions
        {
            MonsterSkills = new MonsterSkillsOptions { Enabled = skills, Monsters = { [Dog] = new MonsterSkillRow() } }
        }));
        await animations.LoadAsync(TestContext.Current.CancellationToken);
        return (animations, log);
    }

    private void Write(string path, string text)
    {
        var file = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    public void Dispose() => Directory.Delete(_root, true);
}
