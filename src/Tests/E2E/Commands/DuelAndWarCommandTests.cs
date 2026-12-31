using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.GuildWars;
using Pallasite.Game.Matches;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.API.Features;
using Pallasite.API.Game.Types.Combat;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace E2E;

/// <summary>The staff commands on arena duels and guild wars</summary>
public sealed class DuelAndWarCommandTests
{
    private static readonly ArenaSite Site = new(TestServer.MapName, [(800, 800), (802, 800)], [(810, 800), (812, 800)]);

    [Fact]
    public async Task TheStaffListsAndEndsDuelsAndWars_AndAPlayerCannotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            GameSettings = o => (o.Guild.WarMinMembers, o.Guild.WarCommandSeconds, o.Guild.WarStartSeconds, o.Guild.DeclareCooldownMinutes) = (1, 0, 1, 0)
        };
        await server.InitializeAsync();
        var (staff, _) = await server.EnterGameAsync("chefe5", "Chefe", ct);
        await using var _s = staff;
        var (a, _) = await server.EnterGameAsync("duelo5a", "Um", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("duelo5b", "Dois", ct);
        await using var _b = b;

        foreach (var line in new[] { "/duel_list", "/end_duel Um", "/end_all_duel", "/gwlist", "/gwstop A B", "/gwcancel A B" })
        {
            await a.ChatAsync(line, ct);
            await SaysAsync(a, CommandTexts.NoPermission.Format(Language.Pt), ct);
        }

        await server.OnTheTickAsync(() => server.Player("Chefe").Groups.Add(PermGroup.OperatorGroup));

        async Task RunAsync(string line, string answer)
        {
            await staff.ChatAsync(line, ct);
            await SaysAsync(staff, answer, ct);
        }

        await RunAsync("/duel_list", Texts.Gm.NoDuels.Format(Language.Pt));
        await RunAsync("/gwlist", Texts.Gm.NoWars.Format(Language.Pt));
        await RunAsync("/end_duel Ninguem", Texts.Gm.TargetNotFound.Format(Language.Pt));
        await RunAsync("/end_duel Um", Texts.Gm.NotInDuel.Format(Language.Pt, "Um"));
        await RunAsync("/gwstop AlfaG BetaG", Texts.Gm.NoSuchWar.Format(Language.Pt, "AlfaG", "BetaG"));
        await RunAsync("/gwcancel AlfaG BetaG", Texts.Gm.NoSuchWar.Format(Language.Pt, "AlfaG", "BetaG"));

        // two duels, one ended by name and one with all
        var service = server.Services.GetRequiredService<ArenaService>();
        var matches = server.Services.GetRequiredService<MatchManager>();
        async Task DuelAsync() => await server.OnTheTickAsync(() =>
            service.TryStart([server.Player("Um").Player.Id], [server.Player("Dois").Player.Id], 20, Site).Started.Should().BeTrue());
        async Task WarpsAsync() => await Task.WhenAll(server.FollowWarpAsync("duelo5a", a, "Um", ct), server.FollowWarpAsync("duelo5b", b, "Dois", ct));

        await DuelAsync();
        await WarpsAsync();
        await staff.ChatAsync("/duel_list", ct);
        await staff.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("Um x Dois", StringComparison.Ordinal), TestServer.ConditionTimeout, ct);
        await RunAsync("/end_duel Um", Texts.Gm.DuelsEnded.Format(Language.Pt, 1));
        await server.OnTheTickAsync(() => matches.Count.Should().Be(0));
        await WarpsAsync(); // sent back
        await DuelAsync();
        await WarpsAsync();
        await RunAsync("/end_all_duel", Texts.Gm.AllDuelsEnded.Format(Language.Pt, 1));
        await server.OnTheTickAsync(() => matches.Count.Should().Be(0));
        await WarpsAsync();

        // two field wars: one stopped as a draw, one cancelled
        var wars = server.Services.GetRequiredService<GuildWarManager>();
        foreach (var (name, guild) in new[] { ("Um", "AlfaG"), ("Dois", "BetaG") })
        {
            using var scope = server.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync(guild, server.Player(name).Player.Id, ct);
            await server.OnTheTickAsync(async () => await server.Player(name).RefreshGuildAsync());
        }

        async Task WarAsync()
        {
            await a.ChatAsync("/war BetaG", ct);
            await b.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, TestServer.ConditionTimeout, ct);
            await b.ChatAsync("/war AlfaG", ct);
            await a.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, TestServer.ConditionTimeout, ct);
        }

        await WarAsync();
        await staff.ChatAsync("/gwlist", ct);
        await staff.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("AlfaG x BetaG: OnWar", StringComparison.Ordinal), TestServer.ConditionTimeout, ct);
        await server.OnTheTickAsync(() => wars.Wars.Single().Busy = true);
        await RunAsync("/gwstop AlfaG BetaG", Texts.Gm.NoSuchWar.Format(Language.Pt, "AlfaG", "BetaG"));
        await server.OnTheTickAsync(() => wars.Wars.Single().Busy = false);
        await RunAsync("/gwstop betag alfag", Texts.Gm.WarEnding.Format(Language.Pt, "AlfaG", "BetaG"));
        await SaysAsync(a, Texts.War.Draw.Format(Language.Pt, "BetaG", 0, 0), ct);
        await server.WaitOnTheTickAsync(() => wars.Wars.Count == 0, "the war gone", ct);
        await WarAsync();
        await RunAsync("/gwcancel AlfaG BetaG", Texts.Gm.WarEnding.Format(Language.Pt, "AlfaG", "BetaG"));
        await SaysAsync(a, Texts.War.MapCancelled.Format(Language.Pt, "AlfaG", "BetaG"), ct);
        await server.WaitOnTheTickAsync(() => wars.Wars.Count == 0, "the war gone", ct);

        await TestServer.WaitUntilAsync(async () => (await GmCommandChangeTests.LinesAsync(server, ct)).Exists(l => l.Detail == "war AlfaG against BetaG cancelled"), "the last line", ct);
        var lines = await GmCommandChangeTests.LinesAsync(server, ct);
        lines.Should().Contain(l => l.Detail == "duel of Um ended").And.Contain(l => l.Detail == "1 duel(s) ended")
            .And.Contain(l => l.Detail == "war AlfaG against BetaG (0-0) stopped as a draw");
        lines.Count(l => l.Result == GmCommandResult.REFUSED).Should().Be(6);
    }

    private static Task<ChatOutcoming> SaysAsync(Client bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text, TestServer.ConditionTimeout, ct);
}
