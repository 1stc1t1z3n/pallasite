using AwesomeAssertions;
using Pallasite.API;
using Pallasite.Game.Persistence;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.Persistence.Entities;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace E2E;

/// <summary>The staff commands on a player's quest state: /getqf, /setqf, /delqf</summary>
public sealed class QuestStateCommandTests
{
    [Fact]
    public async Task TheStaffReads_Sets_AndDeletesAQuestState_AndAPlayerCannotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (staff, _) = await server.EnterGameAsync("chefe", "Chefe", ct);
        await using var _s = staff;
        var (target, _) = await server.EnterGameAsync("alvo", "Alvo", ct);
        await using var _t = target;

        // a player without the right is refused, each command on its own
        foreach (var line in new[] { "/getqf Alvo", "/setqf Alvo x y 1", "/delqf Alvo x" })
        {
            await target.ChatAsync(line, ct);
            await SaysAsync(target, CommandTexts.NoPermission.Format(Language.Pt), ct);
        }

        await server.OnTheTickAsync(() => server.Player("Chefe").Groups.Add(PermGroup.OperatorGroup));
        var quest = "";
        await server.OnTheTickAsync(() => quest = server.Player("Alvo").Quests.Values.OfType<Pallasite.Game.Quest.Quest>()
            .Select(q => q.State.QuestId).Where(id => id.Length > 0).Order(StringComparer.Ordinal).First());

        async Task RunAsync(string line, string answer)
        {
            await staff.ChatAsync(line, ct);
            await SaysAsync(staff, answer, ct);
        }

        await RunAsync("/getqf Ninguem", Texts.Gm.TargetNotFound.Format(Language.Pt));
        await RunAsync("/getqf Alvo nao_ha", Texts.Gm.QuestUnknown.Format(Language.Pt, "Alvo"));
        await RunAsync($"/setqf Alvo {quest} kills -5", $"{quest}: @state=- kills=-5");
        await RunAsync($"/setqf Alvo {quest} @state hunting", $"{quest}: @state=hunting kills=-5");
        await RunAsync($"/setqf Alvo {quest} a 2", $"{quest}: @state=hunting a=2 kills=-5");
        await RunAsync($"/getqf Alvo {quest}", $"{quest}: @state=hunting a=2 kills=-5");
        await RunAsync("/getqf Alvo", $"{quest}: @state=hunting a=2 kills=-5");
        await RunAsync($"/setqf Alvo {quest} BAD 1", Texts.Gm.QuestValue.Format(Language.Pt));
        await RunAsync($"/setqf Alvo {quest} a muito", Texts.Gm.QuestValue.Format(Language.Pt));
        await RunAsync($"/setqf Alvo {quest} @state BAD", Texts.Gm.QuestValue.Format(Language.Pt));
        await RunAsync($"/delqf Alvo {quest} b", Texts.Gm.QuestNoFlag.Format(Language.Pt));
        // while the target reads a page of that quest it is not changed under him
        await server.OnTheTickAsync(() => server.Player("Alvo").CurrentQuest = server.Player("Alvo").Quests.Values.OfType<Pallasite.Game.Quest.Quest>().First(q => q.State.QuestId == quest));
        await RunAsync($"/setqf Alvo {quest} a 3", Texts.Gm.QuestPageOpen.Format(Language.Pt, "Alvo"));
        await RunAsync($"/delqf Alvo {quest}", Texts.Gm.QuestPageOpen.Format(Language.Pt, "Alvo"));
        await server.OnTheTickAsync(() => server.Player("Alvo").CurrentQuest = null);
        await RunAsync($"/delqf Alvo {quest} a", $"{quest}: @state=hunting kills=-5");
        await RunAsync($"/delqf Alvo {quest}", $"{quest}: @state=-");

        // the lines are written behind: the last command's one is waited for
        await TestServer.WaitUntilAsync(async () => (await GmCommandChangeTests.LinesAsync(server, ct)).Exists(l => l.Detail == $"Alvo: quest {quest}: @state=hunting kills=-5 -> {quest}: @state=-"), "the line of the reset", ct);
        var lines = await GmCommandChangeTests.LinesAsync(server, ct);
        lines.Should().Contain(l => l.Detail == $"Alvo: quest {quest}: @state=hunting a=2 kills=-5 -> {quest}: @state=hunting kills=-5");
        lines.Count(l => l.Result == GmCommandResult.REFUSED).Should().Be(3);
    }

    private static Task<ChatOutcoming> SaysAsync(Client bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text, TestServer.ConditionTimeout, ct);
}
