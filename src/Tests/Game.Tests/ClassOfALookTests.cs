using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Features.Arena;
using Pallasite.Game.Extensions;
using Pallasite.Game.Market;
using Pallasite.Game.PartyFinding;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Quest.Scripts;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>What each of the eight looks of a character gets from the rules that ask for its class</summary>
public sealed class ClassOfALookTests
{
    public static TheoryData<EPlayerClassGendered, EPlayerClass, bool> Looks => new()
    {
        { EPlayerClassGendered.WARRIOR_MALE, EPlayerClass.WARRIOR, false },
        { EPlayerClassGendered.NINJA_FEMALE, EPlayerClass.NINJA, true },
        { EPlayerClassGendered.SURA_MALE, EPlayerClass.SURA, false },
        { EPlayerClassGendered.SHAMAN_FEMALE, EPlayerClass.SHAMAN, true },
        { EPlayerClassGendered.WARRIOR_FEMALE, EPlayerClass.WARRIOR, true },
        { EPlayerClassGendered.NINJA_MALE, EPlayerClass.NINJA, false },
        { EPlayerClassGendered.SURA_FEMALE, EPlayerClass.SURA, true },
        { EPlayerClassGendered.SHAMAN_MALE, EPlayerClass.SHAMAN, false },
    };

    private sealed record Expected(
        string Name, EAntiFlags Flag, ESkill FirstOfPathA, string Arena);

    private static Expected Of(EPlayerClass @class) => @class switch
    {
        EPlayerClass.WARRIOR => new("Warrior", EAntiFlags.WARRIOR, ESkill.THREE_WAY_CUT, "level 10 Warrior"),
        EPlayerClass.NINJA => new("Assassin", EAntiFlags.ASSASSIN, (ESkill)31, "level 10 Ninja"),
        EPlayerClass.SURA => new("Sura", EAntiFlags.SURA, (ESkill)61, "level 10 Sura"),
        _ => new("Shaman", EAntiFlags.SHAMAN, (ESkill)91, "level 10 Shaman"),
    };

    [Theory]
    [MemberData(nameof(Looks))]
    public void StartingKit_AndPartyFinder(EPlayerClassGendered look, EPlayerClass @class, bool female)
    {
        NewCharacterOptions.ClassName(look).Should().Be(Of(@class).Name);
        FinderDropList.ClassFlags((byte)look).Should()
            .Be((uint)(Of(@class).Flag | (female ? EAntiFlags.FEMALE : EAntiFlags.MALE)));
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task APlayerOfTheLook_WearsAndLearnsAsItsClass(EPlayerClassGendered look, EPlayerClass @class, bool female)
    {
        using var play = await QuestPlay.StartAsync(Shipped("sino_01"),
            new QuestPlayOptions { Class = look, Level = 9 }, 0, _ => { }, TestContext.Current.CancellationToken);
        var player = play!.Player;

        player.Job.Should().Be(@class); // the bonus and the resistance by class follow it: AttackBonusTests.Pvp_EachJob
        player.AntiFlagClass.Should().Be(Of(@class).Flag);
        player.AntiFlagGender.Should().Be(female ? EAntiFlags.FEMALE : EAntiFlags.MALE);

        var quest = player.Quests.Values.OfType<ScriptQuest>().Single();
        quest.ClassIndex.Should().Be((int)@class);
        quest.HasPathPoint().Should().BeFalse();
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        play.RaiseSkill(0).Should().BeNull();
        player.Skills[Of(@class).FirstOfPathA]!.Level.Should().Be((ESkillLevel)1);
        quest.HasPathPoint().Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public void MarketFilterAndArenaName(EPlayerClassGendered look, EPlayerClass @class, bool female)
    {
        // one item only the class may use, one only it may not
        var all = EAntiFlags.WARRIOR | EAntiFlags.ASSASSIN | EAntiFlags.SURA | EAntiFlags.SHAMAN;
        var now = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        IndexRow Row(uint number, EAntiFlags anti) => new(
            new MarketListing { Number = number, Price = 10, Count = 1, VisibleAt = now, EndsAt = now.AddDays(1) },
            "item", 1, 0, 0, (uint)anti, 10);
        var copy = new MarketCopy(ImmutableArray.Create(Row(1, all & ~Of(@class).Flag), Row(2, Of(@class).Flag)),
            ImmutableDictionary<uint, uint>.Empty);
        List<uint> Found(byte job) => MarketIndex
            .Search(copy, new MarketFilter(job, 255, 255, 0, 255, 0, uint.MaxValue, ""), Guid.NewGuid(), now, null)
            .Select(x => x.Number).ToList();

        Found((byte)@class).Should().Equal([1u], $"{look} (female: {female})");
        Found(255).Should().Equal(1u, 2u);
        Found(4).Should().Equal([1u, 2u], "a number that is no class filters nothing");

        new ArenaWho([(@class, (byte)10)]).Describe(Language.En).Should().Be(Of(@class).Arena);
    }

    private static string Shipped(string id)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "content", "quests", id + ".quest");
    }
}
