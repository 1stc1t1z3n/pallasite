using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace E2E;

/// <summary>The staff commands /eclipse, /xmas_snow, /notice_map and /cooltime</summary>
public sealed class WorldCommandTests
{
    [Fact]
    public async Task TheStaffChangesTheSky_ShoutsOnTheMap_AndLosesTheSkillWaits_AndAPlayerCannotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (staff, _) = await server.EnterGameAsync("chefe4", "Chefe", ct);
        await using var _s = staff;
        var (other, _) = await server.EnterGameAsync("outro4", "Outro", ct);
        await using var _o = other;

        foreach (var line in new[] { "/eclipse 1", "/xmas_snow 1", "/notice_map oi", "/cooltime" })
        {
            await other.ChatAsync(line, ct);
            await SaysAsync(other, CommandTexts.NoPermission.Format(Language.Pt), ct);
        }

        await server.OnTheTickAsync(() => server.Player("Chefe").Groups.Add(PermGroup.OperatorGroup));

        await staff.ChatAsync("/eclipse 2", ct);
        await SaysAsync(staff, Texts.Gm.ValueInvalid.Format(Language.Pt), ct);
        await staff.ChatAsync("/xmas_snow -1", ct);
        await SaysAsync(staff, Texts.Gm.ValueInvalid.Format(Language.Pt), ct);
        await staff.ChatAsync("/eclipse 1", ct);
        await SaysAsync(other, "DayMode dark", ct);
        await staff.ChatAsync("/xmas_snow 1", ct);
        await SaysAsync(other, "xmas_snow 1", ct);

        // one who comes in later is told of what is on
        var (late, _) = await server.EnterGameAsync("tarde4", "Tarde", ct);
        await using var _l = late;
        await SaysAsync(late, "DayMode dark", ct);
        await SaysAsync(late, "xmas_snow 1", ct);
        await staff.ChatAsync("/eclipse 0", ct);
        await SaysAsync(late, "DayMode light", ct);

        await staff.ChatAsync("/notice_map \"ola mapa\"", ct);
        await other.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE && m.Message == "ola mapa", TestServer.ConditionTimeout, ct);

        await staff.ChatAsync("/cooltime", ct);
        await SaysAsync(staff, Texts.Gm.NoSkillWaits.Format(Language.Pt), ct);
        await server.OnTheTickAsync(() => (((PlayerEntity)server.Player("Chefe")).NoSkillWaits, ((PlayerEntity)server.Player("Outro")).NoSkillWaits).Should().Be((true, false)));

        await TestServer.WaitUntilAsync(async () => (await GmCommandChangeTests.LinesAsync(server, ct)).Exists(l => l.Detail == "Chefe: no skill waits"), "the last line", ct);
        var lines = await GmCommandChangeTests.LinesAsync(server, ct);
        lines.Should().Contain(l => l.Detail == "flag night: 0 -> 1").And.Contain(l => l.Detail == "flag night: 1 -> 0").And.Contain(l => l.Detail == "flag xmas_snow: 0 -> 1");
        lines.Should().Contain(l => l.Arguments.Contains("ola mapa"), "the text of the notice is on its line, as for the other notices");
        lines.Count(l => l.Result == GmCommandResult.REFUSED).Should().Be(4);
    }

    private static Task<ChatOutcoming> SaysAsync(Client bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text, TestServer.ConditionTimeout, ct);
}
