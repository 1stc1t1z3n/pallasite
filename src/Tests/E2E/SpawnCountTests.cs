using AwesomeAssertions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Pallasite.API.Packets;
using Pallasite.API.Game.Types.Monsters;
using Xunit;

namespace E2E;

/// <summary>The count of a spawn line (no public source): so many of it alive at the same time, and a turn of its clock brings back all that are missing</summary>
public sealed class SpawnCountTests
{
    /// <summary>A line of a map's file with a time of 0 never appears (no public source), and the start says how many were left out</summary>
    [Fact]
    public async Task ALineWithATimeOfZero_NeverAppears_AndTheMapSaysHowManyWereLeftOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            DataFiles = new Dictionary<string, string>
            {
                [$"maps/{TestServer.MapName}/regen.txt"] = "m\t700\t701\t3\t3\t0\t0\t0s\t100\t5\t101\nm\t690\t701\t3\t3\t0\t0\t2s\t100\t2\t101\n",
                [$"maps/{TestServer.MapName}/npc.txt"] = "m\t680\t701\t0\t0\t0\t1\t0s\t100\t1\t101\n",
            },
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("semtempo", "Semtempo", ct);
        await using var _ = bot;
        var map = (Map)server.Player("Semtempo").Map!;

        await server.WaitOnTheTickAsync(() => map.Entities.OfType<MonsterEntity>().Count() == 2, "the two of the line with a time", ct);
        server.Logs.Should().ContainSingle(l => l.Contains("2 spawn lines have a time of 0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALineOfThreeGroupsAndOneOfFiveMonsters_AreWholeAgainAfterTheirLeadersDieAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // near the start (file units: hundreds from the corner of the map): groups of a leader and two, and single monsters
        await using var server = new TestServer
        {
            DataFiles = new Dictionary<string, string>
            {
                ["group.txt"] = "Group\tPack\n{\n\tVnum\t900\n\tLeader\tDog\t101\n\t1\tDog\t101\n\t2\tDog\t101\n}\n",
                [$"maps/{TestServer.MapName}/regen.txt"] = "g\t680\t701\t3\t3\t0\t0\t2s\t100\t3\t900\nm\t700\t701\t3\t3\t0\t0\t2s\t100\t5\t101\n",
            },
            Configuration = new Dictionary<string, string?> { ["Game:Respawn:SpreadClocks"] = "true" },
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("contagem", "Contagem", ct);
        await using var _ = bot;
        var map = (Map)server.Player("Contagem").Map!;

        List<MonsterEntity> Alive(ESpawnPointType type) => [.. map.Entities.OfType<MonsterEntity>().Where(m => !m.Dead && m.Group?.SpawnPoint?.Type == type)];
        List<MonsterEntity> Leaders(ESpawnPointType type) => [.. Alive(type).Select(m => m.Group!).Distinct().Where(g => !g.LeaderGone).Select(g => g.Leader!)];

        await server.WaitOnTheTickAsync(() => Alive(ESpawnPointType.GROUP).Count == 9 && Alive(ESpawnPointType.MONSTER).Count == 5,
            "3 groups of 3 and 5 monsters at the start", ct);

        List<uint> killed = [];
        await server.OnTheTickAsync(() =>
        {
            foreach (var leader in Leaders(ESpawnPointType.GROUP).Take(2).Concat(Leaders(ESpawnPointType.MONSTER).Take(2)).ToList())
            {
                killed.Add(leader.Vid);
                leader.Die();
            }
        });
        await bot.WaitForAsync<CharacterDead>(d => d.Vid == killed[^1], HeadlessClient.DefaultTimeout, ct);

        // 3 whole groups and the 2 followers left of each of the two that lost their leader
        await server.WaitOnTheTickAsync(() => Leaders(ESpawnPointType.GROUP).Count == 3 && Alive(ESpawnPointType.GROUP).Count == 13 &&
                                              Alive(ESpawnPointType.MONSTER).Count == 5, "all that were missing are back", ct);
        await Task.Delay(TimeSpan.FromSeconds(5), ct); // two more turns
        await server.OnTheTickAsync(() => (Alive(ESpawnPointType.GROUP).Count, Alive(ESpawnPointType.MONSTER).Count).Should().Be((13, 5)));
    }
}
