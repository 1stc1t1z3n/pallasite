using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// QC-05, M5 "The Fallen Stone" (sino_05) played with the real text file: a stone that falls counts for every group that hit it and is near,
/// not for a player alone, and the Captain pays the armor of the class.
/// </summary>
public sealed class FallenStoneQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static string ContentRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_05.json"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_05.json"), "content", "quests");
    }

    private static async Task<(HeadlessClient Bot, PlayerEntity Player)> EnterAsync(TestServer server, string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, EPlayerClassGendered.SURA_MALE);
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, FallenStoneQuest.MinimumLevel);
            player.Quests.Values.OfType<CrackedClapperQuest>().Single().State.SetName("done");
        });
        return (bot, player);
    }

    private static async Task JoinAsync(HeadlessClient leadBot, PlayerEntity lead, HeadlessClient guestBot, PlayerEntity guest, CancellationToken ct)
    {
        await leadBot.SendAsync(new PartyInviteRequest { Vid = guest.Vid }, ct);
        await guestBot.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guestBot.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await leadBot.WaitForAsync<PartyLink>(p => p.Pid == guest.Player.Id, Timeout, ct);
    }

    private static string StateOf(PlayerEntity p) => p.Quests.Values.OfType<FallenStoneQuest>().Single().State.Name;

    [Fact]
    public async Task OneStone_CountsForEveryGroupThatHitIt_NotForAPlayerAloneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            ExtraExperience = "6000\n8000\n9000\n10000\n11000\n",
            Npcs = [FallenStoneQuest.Captain, CrackedClapperQuest.Smith],
            Copies = [FallenStoneQuest.Stone],
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/sino_05.json"] = await File.ReadAllTextAsync(Path.Combine(ContentRoot(), "sino_05.json"), ct),
                ["shipped/sino_04.json"] = "{}", // M4 must be on to be done
            },
            GameSettings = o => o.Quests.StrictTexts = true,
        };
        await server.InitializeAsync();
        var (aBot, a) = await EnterAsync(server, "Alfa", ct);
        var (bBot, b) = await EnterAsync(server, "Beta", ct);
        var (cBot, c) = await EnterAsync(server, "Gama", ct);
        var (dBot, d) = await EnterAsync(server, "Delta", ct);
        var (eBot, e) = await EnterAsync(server, "Epsilon", ct);
        await using var _ = aBot;
        await using var _b = bBot;
        await using var _c = cBot;
        await using var _d = dBot;
        await using var _e = eBot;
        await JoinAsync(aBot, a, bBot, b, ct);
        await JoinAsync(cBot, c, dBot, d, ct);
        await server.OnTheTickAsync(() =>
        {
            foreach (var p in new[] { a, b, c, d, e }) p.Quests.Values.OfType<FallenStoneQuest>().Single().State.SetName("stone");
        });

        var stone = server.SpawnMonster(FallenStoneQuest.Stone, a.PositionX + 100, a.PositionY);
        await aBot.WaitForAsync<SpawnCharacter>(s => s.Vid == stone.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            stone.Damage(c, EDamageType.NORMAL, (int)(stone.Health / 4));
            stone.Damage(e, EDamageType.NORMAL, (int)(stone.Health / 4));
            stone.Damage(a, EDamageType.NORMAL, int.MaxValue); // the kill: another group and a player alone have hit it too
        });

        await Task.Delay(1500, ct);
        $"{StateOf(a)} {StateOf(b)} {StateOf(c)} {StateOf(d)} {StateOf(e)} dead={stone.Dead}".Should().Be("fell fell fell fell stone dead=True");
        StateOf(e).Should().Be("stone", "a player alone does not count");

        var captain = server.SpawnGuard(TestServer.WildDog, a.PositionX + 100, a.PositionY + 100, FallenStoneQuest.Captain);
        await aBot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);
        await aBot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(StateOf(a) == "done"), "the reward", ct);
        a.Inventory.Items.Should().Contain(i => i.ItemId == FallenStoneQuest.Storm);
    }
}
