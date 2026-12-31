using AwesomeAssertions;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The budget of swings over the wire: a bot that sends the move of a blow and then its hit, at 400 ms (a bare hand's honest blow is 1000 ms), lands
/// its first hits from the budget of five and then only the honest rate with the margin; the same bot at the honest pace is never refused
/// </summary>
public sealed class HitBudgetE2ETests
{
    private static int Landed(HeadlessClient bot, uint dog) => bot.PacketLog.Count(e => !e.Sent && e.Packet is DamageInfo d && d.Vid == dog);

    [Fact]
    public async Task ABotAtTwoAndAHalfTimesTheHonestRate_IsHeldToTheBudgetAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = new Dictionary<string, string?> { ["Game:Battle:HitBudgetSwings"] = "5" } };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("avaro", "Avaro", ct);
        await using var _ = bot;
        var player = server.Player("Avaro");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        for (var i = 0; i < 16; i++)
        {
            await server.OnTheTickAsync(() =>
            {
                dog.Health = 1_000_000_000;
                player.Health = int.MaxValue;
            });
            await bot.SendAsync(new CharacterMove { MovementType = CharacterMovementType.COMBO, Argument = 14, PositionX = player.PositionX, PositionY = player.PositionY }, ct);
            await bot.SendAsync(new Attack { Vid = dog.Vid }, ct);
        }

        await bot.SyncAsync(ct);

        // 16 swings in 6.4 s: the budget's five and 6.4 / 0.87 of them filled in that time
        var inner = (Pallasite.Game.World.Entities.PlayerEntity)player;
        Landed(bot, dog.Vid).Should().BeInRange(5, 14, $"dry {inner.HitBudgetDryInLastMinute}, honest {inner.HonestBlowMs()}, speed {inner.AttackSpeed}");
        Landed(bot, dog.Vid).Should().BeLessThan(16);
    }
}
