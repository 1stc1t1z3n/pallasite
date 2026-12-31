using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>An item bonus that regenerates (HP_REGEN): the client is told a bigger step of life than a player without it gets</summary>
public sealed class BonusRegenTests
{
    [Fact]
    public async Task AHealthRegenBonus_GivesABiggerStep_AndTheClientIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("regen1", "Regen1", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Regen1");
        long max = 0;
        await server.OnTheTickAsync(() =>
        {
            player.AddAffect(300, EApplyType.MAX_HP, 100_000, 0, 0, 0);
            player.AddAffect(301, EApplyType.HP_REGEN, 30, 0, 0, 0);
            max = player.GetPoint(EPoint.MAX_HP);
            player.Health = 1;
        });

        var change = await bot.WaitForAsync<CharacterPointChange>(p => p.Type == (byte)EPoint.HP && p.Amount > 0, TimeSpan.FromSeconds(30), ct);

        // the idle step is 15 plus 5 % of the maximum; 30 % more of it
        change.Amount.Should().Be(BonusRules.Regen(15 + (int)(max * 0.05), 30, 100));
    }

    [Fact]
    public async Task AWoundedPlayerWhoWasJustHit_StillRecovers_TheSmallerStepAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("regen2", "Regen2", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Regen2");
        long max = 0;
        await server.OnTheTickAsync(() =>
        {
            player.AddAffect(300, EApplyType.MAX_HP, 100_000, 0, 0, 0);
            max = player.GetPoint(EPoint.MAX_HP);
            player.Health = 1;
        });

        var waiting = bot.WaitForAsync<CharacterPointChange>(p => p.Type == (byte)EPoint.HP && p.Amount > 0, TimeSpan.FromSeconds(30), ct);
        while (!waiting.IsCompleted)
        {
            // a blow taken every half second: combat never stops the recovery, it only makes it 15 + 1 %
            await server.OnTheTickAsync(() => player.NoteAct());
            await Task.Delay(500, ct);
        }

        var change = await waiting;

        change.Amount.Should().Be((int)(15 + max / 100));
    }
}
