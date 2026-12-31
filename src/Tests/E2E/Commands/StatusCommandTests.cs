using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace E2E;

/// <summary>The staff commands /stun, /slow and /affect_remove</summary>
public sealed class StatusCommandTests
{
    [Fact]
    public async Task TheStaffStuns_Slows_AndTakesAffectsOff_AndAPlayerCannotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (staff, _) = await server.EnterGameAsync("chefe2", "Chefe", ct);
        await using var _s = staff;
        var (target, _) = await server.EnterGameAsync("alvo2", "Alvo", ct);
        await using var _t = target;

        foreach (var line in new[] { "/stun Chefe", "/slow Chefe", "/affect_remove Chefe" })
        {
            await target.ChatAsync(line, ct);
            await SaysAsync(target, CommandTexts.NoPermission.Format(Language.Pt), ct);
        }

        await server.OnTheTickAsync(() => server.Player("Chefe").Groups.Add(PermGroup.OperatorGroup));
        PlayerEntity Alvo() => (PlayerEntity)server.Player("Alvo");

        async Task RunAsync(string line, string answer)
        {
            await staff.ChatAsync(line, ct);
            await SaysAsync(staff, answer, ct);
        }

        foreach (var command in new[] { "stun", "slow", "affect_remove" })
        {
            await RunAsync($"/{command} Ninguem", Texts.Gm.TargetNotFound.Format(Language.Pt));
        }

        await RunAsync("/stun Alvo 0", Texts.Gm.StatusSeconds.Format(Language.Pt, 60));
        await RunAsync("/slow Alvo 61", Texts.Gm.StatusSeconds.Format(Language.Pt, 60));
        await RunAsync("/affect_remove Alvo nada", Texts.Gm.UnknownApply.Format(Language.Pt, "nada"));

        await server.OnTheTickAsync(() =>
        {
            Alvo().Random = Game.Tests.FixedRandom.Lowest; // the immunity holds 9 times in 10
            Alvo().AddAffect(900, EApplyType.IMMUNE_STUN, 1, 0, 60, 0);
        });
        await RunAsync("/stun Alvo", Texts.Gm.StatusNotApplied.Format(Language.Pt, "Alvo"));
        await server.OnTheTickAsync(() => Alvo().RemoveAffects(900));
        await RunAsync("/stun Alvo", Texts.Gm.StatusApplied.Format(Language.Pt, "Alvo", 30));
        await RunAsync("/slow Alvo 20", Texts.Gm.StatusApplied.Format(Language.Pt, "Alvo", 20));
        await RunAsync("/slow Alvo 20", Texts.Gm.StatusNotApplied.Format(Language.Pt, "Alvo"));
        await server.OnTheTickAsync(() => (Alvo().IsStunned, Alvo().IsSlowed).Should().Be((true, true)));

        await server.OnTheTickAsync(() =>
        {
            Alvo().AddAffect(SavedAffectRows.Command + (uint)EApplyType.MOV_SPEED, EApplyType.MOV_SPEED, 10, 0, 60, 0);
            Alvo().AddAffect(SavedAffectRows.Command + (uint)EApplyType.CRITICAL_PCT, EApplyType.CRITICAL_PCT, 10, 0, 60, 0);
        });
        await RunAsync("/affect_remove Alvo", $"{SavedAffectRows.Command + (uint)EApplyType.MOV_SPEED}: MOV_SPEED 10");
        bool Has(EApplyType apply) => Alvo().HasAffect(SavedAffectRows.Command + (uint)apply);

        await RunAsync("/affect_remove Alvo MOV_SPEED", Texts.Gm.AffectsRemoved.Format(Language.Pt, "Alvo"));
        await server.OnTheTickAsync(() => (Has(EApplyType.MOV_SPEED), Has(EApplyType.CRITICAL_PCT), Alvo().IsStunned).Should().Be((false, true, true)));
        await RunAsync("/affect_remove Alvo all", Texts.Gm.AffectsRemoved.Format(Language.Pt, "Alvo"));
        await server.OnTheTickAsync(() => (Has(EApplyType.CRITICAL_PCT), Alvo().IsStunned, Alvo().IsSlowed).Should().Be((false, false, false)));

        await TestServer.WaitUntilAsync(async () => (await GmCommandChangeTests.LinesAsync(server, ct)).Exists(l => l.Detail == "Alvo: affects removed (all)"), "the last line", ct);
        var lines = await GmCommandChangeTests.LinesAsync(server, ct);
        lines.Should().Contain(l => l.Detail == "Alvo: stun for 30 s").And.Contain(l => l.Detail == "Alvo: slow for 20 s");
        lines.Count(l => l.Result == GmCommandResult.REFUSED).Should().Be(3);
    }

    private static Task<ChatOutcoming> SaysAsync(Client bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text, TestServer.ConditionTimeout, ct);
}
