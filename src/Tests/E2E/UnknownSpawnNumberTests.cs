using AwesomeAssertions;
using Pallasite.Game;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

/// <summary>A number in a spawn or group file that the monsters' table does not have is said once at the start and left out; everything else comes</summary>
public sealed class UnknownSpawnNumberTests
{
    private const string Good = "m\t700\t701\t3\t3\t0\t0\t2s\t100\t1\t101\n";

    private static string Group(int id, int leader, params int[] members) =>
        $"Group\tPack{id}\n{{\n\tVnum\t{id}\n\tLeader\tA\t{leader}\n{string.Concat(members.Select((m, i) => $"\t{i + 1}\tA\t{m}\n"))}}}\n";

    public static TheoryData<string, string, string, string, int> Cases => new()
    {
        // what, group.txt, group_group.txt, a line of regen.txt beside the good one, how many stand
        { "line", "", "", "m\t690\t701\t3\t3\t0\t0\t2s\t100\t2\t999999\n", 1 },
        { "member", Group(900, 101, 999999, 101), "", "g\t680\t701\t3\t3\t0\t0\t2s\t100\t1\t900\n", 3 },
        { "leader", Group(900, 999999, 101, 101), "", "g\t680\t701\t3\t3\t0\t0\t2s\t100\t1\t900\n", 3 },
        { "collection", Group(900, 999999, 999999), "Group\tAny\n{\n\tVnum\t950\n\t1\t900\t1\n}\n", "r\t680\t701\t3\t3\t0\t0\t2s\t100\t1\t950\n", 1 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task TheMapComesWithoutIt_AndSaysSoOnceAsync(string what, string groups, string collections, string line, int standing)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            DataFiles = new Dictionary<string, string>
            {
                ["group.txt"] = groups,
                ["group_group.txt"] = collections,
                [$"maps/{TestServer.MapName}/regen.txt"] = line + Good,
            },
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("numero", "Numero", ct);
        await using var _ = bot;
        var map = (Map)server.Player("Numero").Map!;

        await server.WaitOnTheTickAsync(() => map.Entities.OfType<MonsterEntity>().Count() == standing, $"{standing} standing without the unknown {what}", ct);
        server.Logs.Should().ContainSingle(l => l.Contains("999999", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AGroupOrCollectionThatDoesNotExist_IsSaidOncePerNumber_AndOneLeftOutIsNotSaidAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        static string Line(string kind, int number) => $"{kind}\t680\t701\t3\t3\t0\t0\t2s\t100\t1\t{number}\n";
        await using var server = new TestServer
        {
            DataFiles = new Dictionary<string, string>
            {
                ["group.txt"] = Group(900, 999999, 999999),
                ["group_group.txt"] = "Group\tAny\n{\n\tVnum\t950\n\t1\t900\t1\n}\n",
                [$"maps/{TestServer.MapName}/regen.txt"] = Line("g", 777777) + Line("g", 777777) + Line("r", 888888) + Line("g", 900) + Line("r", 950) + Good,
            },
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("grupo", "Grupo", ct);
        await using var _ = bot;
        var map = (Map)server.Player("Grupo").Map!;

        await server.WaitOnTheTickAsync(() => map.Entities.OfType<MonsterEntity>().Count() == 1, "the good line", ct);
        var said = server.Logs.Where(l => l.Contains("does not exist: ", StringComparison.Ordinal)).ToList();
        said.Should().HaveCount(2);
        said.Should().ContainSingle(l => l.Contains("group 777777 of its spawn files does not exist: 2 lines", StringComparison.Ordinal));
        said.Should().ContainSingle(l => l.Contains("group collection 888888 ", StringComparison.Ordinal));
        map.SpawnPoints.Should().ContainSingle("the lines left out are never tried again");
    }

    [Fact]
    public async Task WithNoMonstersTable_SpawnLinesStopTheStartAsync()
    {
        var server = ServerWithNoMonsters();
        try
        {
            var start = async () => await server.InitializeAsync();

            (await start.Should().ThrowAsync<FatalLoadException>()).Which.Message.Should().Contain("monsters' table (mob_proto) is empty or missing");
        }
        finally
        {
            try
            {
                await server.DisposeAsync();
            }
            catch (FatalLoadException)
            {
                // the host that did not start says so again as it stops
            }
        }
    }

    private static TestServer ServerWithNoMonsters() => new()
    {
        NoMonsters = true,
        DataFiles = new Dictionary<string, string> { [$"maps/{TestServer.MapName}/regen.txt"] = Good },
    };
}
