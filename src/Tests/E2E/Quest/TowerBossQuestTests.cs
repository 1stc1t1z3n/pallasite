using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A quest to kill the boss of a tower's last floor, fought by a party inside the copy: who it counts for</summary>
public sealed class TowerBossQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private const uint Guard = 101, Boss = 21_009, Helper = 21_002;
    private const string Id = "boss_proof";

    private static readonly string Tower = $$"""
        {
          "id": "last_floor", "map": "metin2_map_a1",
          "entry": { "npc": {{Guard}}, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 800, "y": 800 },
                        "spawn": [ { "monster": {{Boss}}, "x": 815, "y": 815 }, { "monster": {{Helper}}, "x": 817, "y": 815, "count": 3 } ],
                        "until": { "killed": {{Boss}} } } ]
        }
        """;

    private static readonly string Quest = $$"""
        quest boss_proof "A Prova" | "The Proof"

        monster boss = {{Boss}}

        start {
            by itself
            offer {
                tell "Vence o senhor do último andar." | "Defeat the lord of the last floor."
            }
        }

        step fall {
            goal fallen: kill 1 boss "Vencer o senhor" | "Defeat the lord"

            on done {
                tell "Caiu." | "He fell."
                finish {
                    yang 500
                }
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>
    /// It counts for who accepted it and is there, whether he struck or not. Not for one of the party who never accepted it, nor for one who is out on the open
    /// map, although he stands at the very place of the fall
    /// </summary>
    [Fact]
    public async Task TheFallOfTheLastBoss_CountsForThePartyThatIsThere_AndAcceptedTheQuestAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["last_floor.json"] = Tower },
            QuestTexts = new Dictionary<string, string> { [$"shipped/{Id}.quest"] = Quest },
            Copies = [Boss, Helper],
            GameSettings = o => (o.Dungeons.ConsentSeconds, o.Dungeons.WonSeconds, o.Portals.WarpSeconds, o.Portals.FightSeconds, o.Restart.TownSeconds) = (0, 60, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(Guard, TestServer.StartX + 300, TestServer.StartY);

        // the first leads and strikes, the second only stands by, the third never accepts, the fourth accepts and leaves the tower
        string[] names = ["Prova1", "Prova2", "Prova3", "Prova4"];
        var bots = new List<HeadlessClient>();
        try
        {
            foreach (var name in names) bots.Add((await server.EnterGameAsync(name.ToLowerInvariant(), name, ct)).Bot);
            PlayerEntity P(int i) => (PlayerEntity)server.Player(names[i]);

            foreach (var i in new[] { 0, 1, 3 })
            {
                var line = await bots[i].WaitForAsync<QuestInfo>(q => q is { Begin: true, Title: "A Prova" }, Timeout, ct);
                await bots[i].SendAsync(new ScriptButton { Index = line.Index }, ct);
                await bots[i].WaitForAsync<QuestScript>(null, Timeout, ct);
                await bots[i].AnswerQuestAsync(0, ct);
                await server.WaitOnTheTickAsync(() => P(i).QuestOf(Id).State.Name == "fall" && P(i).CurrentQuest is null, "the quest is accepted", ct);
            }

            for (var i = 1; i < names.Length; i++)
            {
                var (leader, member) = (P(0), P(i));
                await bots[0].SendAsync(new PartyInviteRequest { Vid = member.Vid }, ct);
                await bots[i].WaitForAsync<PartyInvite>(p => p.LeaderVid == leader.Vid, Timeout, ct);
                await bots[i].SendAsync(new PartyInviteAnswer { LeaderVid = leader.Vid, Accept = 1 }, ct);
                await bots[0].WaitForAsync<PartyLink>(p => p.Pid == member.Player.Id, Timeout, ct);
            }

            await server.WaitOnTheTickAsync(() => P(0).Map?.GetEntity(guard.Vid) is not null, "the guard", ct);
            await bots[0].SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
            await Task.WhenAll(Enumerable.Range(0, 4).Select(i => server.FollowWarpAsync(names[i].ToLowerInvariant(), bots[i], names[i], ct)));
            var (copy, run) = await server.RunOfAsync(P(0));
            await server.WaitOnTheTickAsync(() => run.Alive >= 4, "the last floor", ct);

            await server.OnTheTickAsync(() => P(3).Die());
            await bots[3].ChatAsync("/restart_town", ct);
            await server.FollowWarpAsync("prova4", bots[3], "Prova4", ct);
            var open = (Map)server.World.GetMapByName(TestServer.MapName)!;

            await server.OnTheTickAsync(() =>
            {
                var boss = run.AliveMonsters.Single(m => m.Proto.Id == Boss);
                for (var i = 0; i < 4; i++) P(i).Move(boss.PositionX, boss.PositionY);
                P(3).SpawnedOn.Should().BeSameAs(open);
                P(2).SpawnedOn.Should().BeSameAs(copy);
                boss.Damage(P(0), EDamageType.NORMAL, 1_000_000);
            });

            await server.WaitOnTheTickAsync(() => P(0).QuestOf(Id).State.Name == "done" && P(1).QuestOf(Id).State.Name == "done", "it counted for both", ct);
            await server.OnTheTickAsync(() =>
            {
                P(2).QuestOf(Id).State.Name.Should().BeEmpty("he never accepted it");
                P(3).QuestOf(Id).State.Name.Should().Be("fall", "he is on another map");
                Enumerable.Range(0, 4).Select(i => P(i).QuestOf(Id).State.GetFlag("fallen")).Skip(2).Should().Equal(0, 0);
            });
            await server.WaitOnTheTickAsync(() => !P(0).RewardPending && !P(1).RewardPending, "the prizes are written", ct);
            await server.OnTheTickAsync(() => (P(0).Player.Gold - P(2).Player.Gold, P(1).Player.Gold - P(3).Player.Gold).Should().Be((500u, 500u)));
        }
        finally
        {
            foreach (var bot in bots) await bot.DisposeAsync();
        }
    }
}
