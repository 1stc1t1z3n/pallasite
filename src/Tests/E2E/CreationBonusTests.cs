using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Packets;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A piece a monster drops comes with its bonuses, and keeps them (docs/design/item-bonuses.md)</summary>
public sealed class CreationBonusTests
{
    [Theory]
    [InlineData(100, 1)] // the table of the tests has one weapon bonus, so one is all there can be
    [InlineData(0, 0)] // a kill group whose last column is 0 never gives any
    public async Task ADroppedSword_IsPickedUpAndThereAfterALoginWithItsBonusesAsync(int column, int bonuses)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            MobDrops = $"Group\tDog\n{{\n\tMob\t{TestServer.WildDog}\n\tType\tkill\n\tkill_drop\t1\n\t1\t{TestServer.Sword}\t1\t1\t{column}\n}}\n"
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("sorte", "Sorte", ct);
        var player = server.Player("Sorte");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await TestServer.KillAsync(bot, player, dog, ct);
        var ground = await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemPickup { Vid = ground.Vid }, ct);
        var picked = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);

        picked.Bonuses.Count(b => b.BonusId != 0).Should().Be(bonuses);
        var drawn = picked.Bonuses.Select(b => (b.BonusId, b.Value)).ToArray();

        await bot.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("sorte", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (again, _) = await server.EnterGameAsync("sorte", "Sorte", ct);
        await using var _a = again;
        var back = await again.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
        back.Bonuses.Select(b => (b.BonusId, b.Value)).Should().Equal(drawn);
    }
}
