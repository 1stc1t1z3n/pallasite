using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>A dungeon takes a click on its guard's NPC only where its guard stands: the same number elsewhere has its own talk</summary>
public sealed partial class DungeonPhaseTests
{
    private MonsterEntity GuardOn(Map map)
    {
        _tick.Get<IMonsterManager>().GetMonster(Seal).Returns(new MonsterData
        {
            Id = Seal, Name = "guard", TranslatedName = "Guard", Type = EEntityType.NPC, Hp = 1, Enchantments = new byte[6], Resists = new byte[11]
        });
        var npc = map.SpawnMonster(Seal, 500, 500)!;
        _tick.Tick();
        return npc;
    }

    private (DungeonManager Manager, DungeonFile File) GuardedBy(string entry = "")
    {
        var file = DungeonFile.Parse("cave.json", File(""" "timeLimitSeconds": 600 """)
            .Replace("\"npc\": 9000", $"\"npc\": {Seal}{entry}", StringComparison.Ordinal));
        file.Entry.Npc.Should().Be(Seal, "setup");
        return (NewManager(file), file);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(""", "guard": { "x": 505, "y": 500 }""", true)]
    [InlineData(""", "guard": { "x": 600, "y": 500 }""", false)] // one of the same number, 100 m from where the file says
    [InlineData(""", "map": "other_map" """, false)]
    public void TheGuardsClick_IsTheDungeons_OnlyWhereTheGuardStands(string entry, bool taken)
    {
        var (manager, _) = GuardedBy(entry);
        var npc = GuardOn(Floor1);
        var player = OnTheFloor();

        manager.Talks(npc, player).Should().Be(taken);
    }

    [Fact]
    public void InACopy_TheGuardsClick_IsTheDungeons_OnlyInItsOwn()
    {
        var (manager, file) = GuardedBy();
        var copy = _tick.World.MakeCopy("test_map", 1)!;
        var npc = GuardOn(copy);
        var player = Player(copy);
        (player.PositionX, player.PositionY) = (npc.PositionX, npc.PositionY);

        manager.Talks(npc, player).Should().BeFalse("a copy of something else");

        copy.Rules = new DungeonRun(copy, file, _tick.Now, Guid.NewGuid(), _tick.World, new Random(1), TimeSpan.FromSeconds(60));
        manager.Talks(npc, player).Should().BeTrue("the way out");
    }
}
