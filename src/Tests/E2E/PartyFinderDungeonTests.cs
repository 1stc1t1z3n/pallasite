using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Finder;
using Pallasite.API.Packets.Party;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A dungeon of the files is a target of the party finder: listed in the window, a group made for it, its drops asked (prize and monsters)</summary>
public sealed class PartyFinderDungeonTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private static uint _request = 1000;

    private static uint Next() => ++_request;

    private const string File = """
        {
          "id": "test_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 2, "maxPlayers": 4, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "prize": { "perDay": 1, "experience": 100, "items": [ { "item": 10, "count": 1, "oneIn": 2 } ] },
          "phases": [ { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 800, "y": 800 } ], "until": { "killed": "all" } } ]
        }
        """;

    [Fact]
    public async Task ADungeonOfTheFiles_IsListed_ItsGroupIsMade_AndItsDropsAreAnsweredAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = File },
            GameSettings = o => o.PartyFinder.Enabled = true,
        };
        await server.InitializeAsync();
        var (leader, _) = await server.EnterGameAsync("dgfinder1", "DgFinder1", ct);
        await using var _a = leader;
        var (guest, _) = await server.EnterGameAsync("dgfinder2", "DgFinder2", ct);
        await using var _b = guest;

        var open = Next();
        await guest.SendAsync(new PartyFinderGet { Request = open, Kind = FinderGetKind.Open }, ct);
        var targets = await guest.WaitForAsync<PartyFinderTargets>(t => t.Request == open, Timeout, ct);
        targets.Entries[0].Should().BeEquivalentTo(new
        {
            Number = (ushort)0, Kind = (byte)1, Id = "test_cave", MinLevel = (byte)1, MaxLevel = (byte)100, MinPlayers = (byte)2, MaxPlayers = (byte)4,
        });

        var list = Next();
        await leader.SendAsync(new PartyFinderAct { Request = list, Kind = FinderActKind.List, Target = 0 }, ct);
        (await leader.WaitForAsync<PartyFinderReply>(r => r.Request == list, Timeout, ct)).Ok.Should().Be(1);
        var parties = Next();
        await guest.SendAsync(new PartyFinderGet { Request = parties, Kind = FinderGetKind.Parties, Target = 0, Page = 0 }, ct);
        (await guest.WaitForAsync<PartyFinderParties>(p => p.Request == parties, Timeout, ct)).Entries.Should().ContainSingle();

        var drops = Next();
        await guest.SendAsync(new PartyFinderGet { Request = drops, Kind = FinderGetKind.Drops, Target = 0 }, ct);
        var answer = await guest.WaitForAsync<PartyFinderDrops>(d => d.Request == drops, Timeout, ct);
        answer.Rows.Should().Contain(r => r.Monster == 0 && r.Item == TestServer.Sword && r.Count == 1 && r.Chance == 50_000_000u, "the prize: 1 in 2");
        answer.Rows.Should().Contain(r => r.Monster == TestServer.WildDog && r.Item == TestServer.WildDogListedItem && r.Count == TestServer.WildDogListedItemCount);
    }
}
