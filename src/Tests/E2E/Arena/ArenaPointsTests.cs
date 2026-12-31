using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Pallasite.API.Packets;
using Xunit;

namespace E2E;

/// <summary>
/// AR-07, from the queue to the table: two bots queue (the lowest level is 1 here), both say yes, they fight, one gives up, and <c>/arena me</c> reads the points
/// of the table. The other scenario: one leaves before the first round, nothing moves and he cannot queue again for five minutes
/// </summary>
public sealed class ArenaPointsTests
{
    private static Dictionary<string, string?> Config(bool seasonOpen) => new()
    {
        ["Features:arena:Enabled"] = "true",
        ["Features:arena:MinLevel"] = "1", // the test server stops far below level 50
        ["Features:arena:Map"] = TestServer.MapName,
        ["Features:arena:Points:TeamA:0:X"] = "800", ["Features:arena:Points:TeamA:0:Y"] = "800",
        ["Features:arena:Points:TeamB:0:X"] = "810", ["Features:arena:Points:TeamB:0:Y"] = "800",
        ["Features:arena:Windows:0:Start"] = "00:00", ["Features:arena:Windows:0:End"] = "23:59",
        ["Features:arena:Season:Open"] = seasonOpen ? "true" : "false",
    };

    [Fact]
    public async Task OutsideTheHours_TheNextOpeningIsNamedInTheReadersLanguageAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // a window of one day, two days from now in the players' zone: closed today, whatever the hour
        var day = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Lisbon").AddDays(2).DayOfWeek;
        var config = Config(seasonOpen: true);
        config["Features:arena:Windows:0:Start"] = "21:00";
        config["Features:arena:Windows:0:End"] = "23:00";
        config["Features:arena:Windows:0:Days:0"] = day.ToString();
        await using var server = new TestServer { Configuration = config };
        await server.InitializeAsync();
        var (pt, _) = await JoinAsync(server, "arenapt", ct);
        await using var _pt = pt;
        var (en, _) = await JoinAsync(server, "arenaen", ct);
        await using var _en = en;
        await en.ChatAsync("/language en", ct);

        string[] dias = ["no domingo", "na segunda", "na terça", "na quarta", "na quinta", "na sexta", "no sábado"];
        var heardPt = pt.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("fechada", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        var heardEn = en.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("is closed", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        await pt.ChatAsync("/arena 1", ct);
        await en.ChatAsync("/arena 1", ct);

        (await heardPt).Message.Should().EndWith($"A arena está fechada. Abre {dias[(int)day]} às 21:00.");
        (await heardEn).Message.Should().EndWith($"The arena is closed. It opens {day} at 21:00.");
    }

    private static async Task<(HeadlessClient Bot, string Name)> JoinAsync(TestServer server, string user, CancellationToken ct)
    {
        var name = char.ToUpperInvariant(user[0]) + user[1..];
        var (bot, _) = await server.EnterGameAsync(user, name, ct);
        return (bot, name);
    }

    // both queue, are called and say yes: the match starts and both follow the warp
    private static async Task StartAsync(TestServer server, HeadlessClient a, string nameA, HeadlessClient b, string nameB, bool followB, CancellationToken ct)
    {
        var calledA = a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("para aceitar ou recusar", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        var calledB = b.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("para aceitar ou recusar", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        var seen = new List<string>();
        _ = a.WaitForAsync<ChatOutcoming>(m => { lock (seen) seen.Add(m.Message); return false; }, TimeSpan.FromSeconds(60), ct).ContinueWith(_ => { }, TaskScheduler.Default);
        await a.ChatAsync("/arena 1", ct);
        await b.ChatAsync("/arena 1", ct);
        try { await Task.WhenAll(calledA, calledB); }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("no call came; A heard: " + string.Join(" | ", seen.ToArray()));
        }
        await a.ChatAsync("/arena yes", ct);
        await b.ChatAsync("/arena yes", ct);
        await server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct);
        if (followB) await server.FollowWarpAsync(nameB.ToLowerInvariant(), b, nameB, ct);
    }

    private static Task<Notice> StateAsync(HeadlessClient bot, byte state, CancellationToken ct) =>
        bot.WaitForAsync<Notice>(n => n.Kind == Notice.KindArenaState && n.Payload[0] == state, TimeSpan.FromSeconds(40), ct);

    [Fact]
    public async Task TheWindowAsks_AndGetsItsInfoAndTheRanking_AsNoticesAndNotAsChatAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = Config(seasonOpen: true) };
        await server.InitializeAsync();
        var (a, _) = await JoinAsync(server, "janela1", ct);
        await using var _a = a;
        var (old, _) = await JoinAsync(server, "janela2", ct); // never asked for notices
        await using var _o = old;
        await a.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
        await StateAsync(a, 0, ct);

        await a.ChatAsync("/arena info 1", ct);
        var info = (await a.WaitForAsync<Notice>(n => n.Kind == Notice.KindArenaInfo, TimeSpan.FromSeconds(20), ct)).Payload.ToArray();

        info.Length.Should().Be(Notice.ArenaInfoPayloadSize + 1);
        info[37].Should().Be(1, "the season is open");
        info[0].Should().Be(1, "the mode");
        BitConverter.ToUInt32(info, 7).Should().Be(1000u, "the start points");
        info[6].Should().Be(0, "unproven: no match yet");
        BitConverter.ToUInt16(info, 11).Should().Be(0, "not listed");
        BitConverter.ToUInt16(info, 16).Should().Be(0, "matches");
        (info[26], info[27]).Should().Be(((byte)0, (byte)0), "nobody is queued");
        (BitConverter.ToUInt16(info, 28), BitConverter.ToUInt16(info, 30)).Should().Be(((ushort)0, (ushort)1439), "the hours of the test: 00:00 to 23:59");

        await a.ChatAsync("/arena top 1", ct);
        var rows = (await a.WaitForAsync<Notice>(n => n.Kind == Notice.KindArenaRanking, TimeSpan.FromSeconds(20), ct)).Payload.ToArray();
        (rows[0], rows[2], rows[3], rows[4], rows[5]).Should().Be(((byte)1, (byte)0, (byte)1, (byte)0, (byte)Notice.ArenaRowSize), "mode 1, page 0 of 1, no row, the row size");
        rows.Length.Should().Be(Notice.ArenaRankingFixed, "no rows: nobody has the 10 matches to be listed");

        // a client that never asked is told in chat, and gets no notice
        await old.ChatAsync("/arena info 1", ct);
        await old.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("1.000", StringComparison.Ordinal), TimeSpan.FromSeconds(20), ct);
        old.PacketLog.Any(e => !e.Sent && e.Packet is Notice { Kind: Notice.KindArenaInfo or Notice.KindArenaRanking }).Should().BeFalse();
    }

    /// <summary>A closed season (a beta): a client that asked gets the notices, with no season, the start points, no rank, no place and an empty list; the original client keeps its chat lines</summary>
    [Fact]
    public async Task WhileTheSeasonIsClosed_TheWindowGetsItsNotices_AndTheOriginalClientKeepsChatAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = Config(seasonOpen: false) };
        await server.InitializeAsync();
        var (a, _) = await JoinAsync(server, "fechada1", ct);
        await using var _a = a;
        var (old, _) = await JoinAsync(server, "fechada2", ct); // never asked for notices
        await using var _o = old;
        // points of an earlier season stay stored: the closed one still tells the start value, in both notices
        var scores = new Pallasite.Game.Features.FeatureServices("arena", server.Services).GetRequiredService<Pallasite.API.Features.IScores>();
        (await scores.AddAsync([Pallasite.API.Features.ScoreChange.SetTo("points-1-1", ((PlayerEntity)server.Player("Fechada1")).Player.Id, 1400)], ct)).Should().BeTrue();
        await a.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
        await StateAsync(a, 0, ct);

        await a.ChatAsync("/arena info 1", ct);
        var info = (await a.WaitForAsync<Notice>(n => n.Kind == Notice.KindArenaInfo, TimeSpan.FromSeconds(20), ct)).Payload.ToArray();
        info.Length.Should().Be(Notice.ArenaInfoPayloadSize + 1, "no last matches yet");
        info[37].Should().Be(2, "the season is closed");
        (BitConverter.ToUInt16(info, 2), BitConverter.ToUInt16(info, 4)).Should().Be(((ushort)0, ushort.MaxValue), "no season told");
        (info[6], BitConverter.ToUInt32(info, 7), BitConverter.ToUInt16(info, 11)).Should().Be(((byte)0, 1000u, (ushort)0), "rank 0, the start points, no place");

        await a.ChatAsync("/arena top 1", ct);
        var top = (await a.WaitForAsync<Notice>(n => n.Kind == Notice.KindArenaRanking, TimeSpan.FromSeconds(20), ct)).Payload.ToArray();
        (top[2], top[3], top[4], top[5]).Should().Be(((byte)0, (byte)1, (byte)0, (byte)Notice.ArenaRowSize), "one page, no row");
        top.Length.Should().Be(Notice.ArenaRankingFixed);
        (BitConverter.ToUInt16(top, 6), BitConverter.ToUInt32(top, 8)).Should().Be(((ushort)0, 1000u), "no place, the start points");

        await old.ChatAsync("/arena info 1", ct);
        await old.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("ainda não abriu", StringComparison.Ordinal), TimeSpan.FromSeconds(20), ct);
        await old.ChatAsync("/arena top 1", ct);
        await old.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("ainda não abriu", StringComparison.Ordinal), TimeSpan.FromSeconds(20), ct);
        old.PacketLog.Any(e => !e.Sent && e.Packet is Notice { Kind: Notice.KindArenaInfo or Notice.KindArenaRanking }).Should().BeFalse();
    }

    [Fact]
    public async Task TheStates_OfTheQueueTheCallAndTheMatch_AreToldToAClientThatAskedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = Config(seasonOpen: true) };
        await server.InitializeAsync();
        var (a, nameA) = await JoinAsync(server, "estado1", ct);
        await using var _a = a;
        var (b, nameB) = await JoinAsync(server, "estado2", ct);
        await using var _b = b;
        await a.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
        await b.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
        await StateAsync(a, 0, ct); // told once after the ask: out

        var queued = StateAsync(a, 1, ct);
        var calledA = StateAsync(a, 2, ct);
        await a.ChatAsync("/arena 1", ct);
        (await queued).Payload[1].Should().Be(1, "the mode of the queue");
        await b.ChatAsync("/arena 1", ct);
        var called = await calledA;
        called.Payload[1].Should().Be(1);
        BitConverter.ToUInt16(called.Payload.ToArray(), 2).Should().BeGreaterThan(0, "the seconds left to answer");
        BitConverter.ToUInt16(called.Payload.ToArray(), 5).Should().BeGreaterThan(0, "the level of the opponent");
        await StateAsync(b, 2, ct);

        await a.ChatAsync("/arena yes", ct);
        await b.ChatAsync("/arena yes", ct);
        await server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct);
        await server.FollowWarpAsync(nameB.ToLowerInvariant(), b, nameB, ct);
        await a.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct); // a warp is a new stay: the client asks again
        await b.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
        var inMatch = await StateAsync(a, 3, ct);
        inMatch.Payload[13].Should().Be(3, "the rounds of a match");
        var registry = server.Services.GetRequiredService<Pallasite.Game.Matches.MatchRegistry>();
        await TestServer.WaitUntilAsync(async () =>
        {
            var round = false;
            await server.OnTheTickAsync(() => round = registry.Of(server.Player(nameA).Player.Id)?.State == Pallasite.Game.Matches.MatchState.Round);
            return round;
        }, "the first round", TimeSpan.FromSeconds(30), ct);

        await a.ChatAsync("/arena leave", ct); // from the first round on: it counts as lost, and nobody goes back to the queue
        try
        {
            await StateAsync(b, 4, ct); // the result is known
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("b was told: " + string.Join(",", b.PacketLog.Select(p => p.Packet).OfType<Notice>().Where(n => n.Kind == Notice.KindArenaState).Select(n => n.Payload[0])));
        }
    }

    [Fact]
    public async Task AMatchGivenUpInTheRound_MovesThePoints_AndMeReadsThemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = Config(seasonOpen: true) };
        await server.InitializeAsync();
        var (a, nameA) = await JoinAsync(server, "pontos1", ct);
        await using var _a = a;
        var (b, nameB) = await JoinAsync(server, "pontos2", ct);
        await using var _b = b;
        await StartAsync(server, a, nameA, b, nameB, followB: true, ct);
        var registry = server.Services.GetRequiredService<Pallasite.Game.Matches.MatchRegistry>();
        Pallasite.Game.Matches.Match match = null!;
        await TestServer.WaitUntilAsync(async () =>
        {
            await server.OnTheTickAsync(() => match = registry.Of(server.Player(nameA).Player.Id)!);
            return match.State == Pallasite.Game.Matches.MatchState.Round;
        }, "the first round", TimeSpan.FromSeconds(30), ct);

        await a.ChatAsync("/arena leave", ct);
        await server.WaitOnTheTickAsync(() => match.State is Pallasite.Game.Matches.MatchState.Ended or Pallasite.Game.Matches.MatchState.Closed, "the result", TimeSpan.FromSeconds(30), ct);

        // the write leaves the tick: read until it is there. The winner has the points of a win between equals (16), the other lost them
        var winner = b.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("1.016", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        await TestServer.WaitUntilAsync(async () =>
        {
            await b.ChatAsync("/arena me", ct);
            await Task.Delay(500, ct);
            return winner.IsCompleted;
        }, "the points of the winner", TimeSpan.FromSeconds(30), ct);
        await server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct); // he left at once: his exit warp is pending
        var loser = a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("984", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        await a.ChatAsync("/arena me", ct);
        await loser;
    }

    /// <summary>The record: after a match the winner's info has a streak of 1, a best of 1 and the match as his last; the loser's has 0, 0 and the same match as lost; the ranking row has the class</summary>
    [Fact]
    public async Task AfterAMatch_TheInfoHasTheStreakTheBestAndTheLastMatch_AndTheRankingRowHasTheClassAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var config = Config(seasonOpen: true);
        config["Features:arena:Season:MatchesToBeListed"] = "1";
        await using var server = new TestServer { Configuration = config };
        await server.InitializeAsync();
        var (a, nameA) = await JoinAsync(server, "marca1", ct);
        await using var _a = a;
        var (b, nameB) = await JoinAsync(server, "marca2", ct);
        await using var _b = b;
        await StartAsync(server, a, nameA, b, nameB, followB: true, ct);
        var registry = server.Services.GetRequiredService<Pallasite.Game.Matches.MatchRegistry>();
        Pallasite.Game.Matches.Match match = null!;
        await TestServer.WaitUntilAsync(async () =>
        {
            await server.OnTheTickAsync(() => match = registry.Of(server.Player(nameA).Player.Id)!);
            return match.State == Pallasite.Game.Matches.MatchState.Round;
        }, "the first round", TimeSpan.FromSeconds(30), ct);
        await a.ChatAsync("/arena leave", ct);
        await server.WaitOnTheTickAsync(() => match.State is Pallasite.Game.Matches.MatchState.Ended or Pallasite.Game.Matches.MatchState.Closed, "the result", TimeSpan.FromSeconds(30), ct);
        await server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct);
        await a.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
        await b.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);

        // the write leaves the tick: ask until it is there (the window opens again with a second between asks)
        static async Task<byte[]> InfoAsync(HeadlessClient bot, Func<byte[], bool> done, CancellationToken ct)
        {
            byte[] last = [];
            await TestServer.WaitUntilAsync(async () =>
            {
                await bot.ChatAsync("/arena info 1", ct);
                last = (await bot.WaitForAsync<Notice>(n => n.Kind == Notice.KindArenaInfo, TimeSpan.FromSeconds(20), ct)).Payload.ToArray();
                if (!done(last)) await Task.Delay(1100, ct);
                return done(last);
            }, "the record is written", TimeSpan.FromSeconds(40), ct);
            return last;
        }

        static string Name(byte[] info) => System.Text.Encoding.ASCII.GetString(info, 38, 25).TrimEnd('\0');
        var won = await InfoAsync(b, i => BitConverter.ToUInt16(i, 16) == 1 && i[36] == 1, ct);
        (won[24], won[25], won[38 + 33]).Should().Be(((byte)1, (byte)1, (byte)1), "streak and best of the winner, and the season state after the row");
        (won[37], Name(won), won[38 + 26], BitConverter.ToInt16(won, 38 + 27)).Should().Be(((byte)Notice.ArenaLastRowSize, nameA, (byte)0, (short)16), "the row size, who he beat, a win, the points");
        BitConverter.ToUInt32(won, 38 + 29).Should().BeGreaterThan(1_700_000_000u, "the time is in seconds since 1970");

        var lost = await InfoAsync(a, i => BitConverter.ToUInt16(i, 16) == 1 && i[36] == 1, ct);
        (lost[24], lost[25]).Should().Be(((byte)0, (byte)0), "a loss ends the streak");
        (Name(lost), lost[38 + 26], BitConverter.ToInt16(lost, 38 + 27)).Should().Be((nameB, (byte)1, (short)-16));

        await b.ChatAsync("/arena top 1", ct);
        var top = (await b.WaitForAsync<Notice>(n => n.Kind == Notice.KindArenaRanking, TimeSpan.FromSeconds(20), ct)).Payload.ToArray();
        top[5].Should().Be((byte)Notice.ArenaRowSize);
        top.Length.Should().Be(Notice.ArenaRankingFixed + 2 * Notice.ArenaRowSize, "both are listed after 1 match");
        top[Notice.ArenaRankingFixed + 32].Should().Be((byte)server.Player(nameB).Player.PlayerClass, "the class of the first row, the winner");
        top.AsSpan(Notice.ArenaRankingFixed + 33, Notice.ArenaGuildSize).ToArray().Should().OnlyContain(x => x == 0, "no guild");
    }

    [Fact]
    public async Task WhoLeavesBeforeTheFirstRound_MovesNothing_AndCannotQueueForTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = Config(seasonOpen: true) };
        await server.InitializeAsync();
        var (a, nameA) = await JoinAsync(server, "cedo1", ct);
        await using var _a = a;
        var (b, nameB) = await JoinAsync(server, "cedo2", ct);
        await using var _b = b;
        await StartAsync(server, a, nameA, b, nameB, followB: false, ct); // he has come and the other has not: the match waits

        await a.ChatAsync("/arena leave", ct);
        await server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct); // he is out at once: his exit warp is pending

        await a.ChatAsync("/arena 1", ct); // he is not let in: the text names the wait
        await a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("5 minute", StringComparison.Ordinal) || m.Message.Contains("5 minuto", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
    }
}
