using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.Core.Networking;
using Pallasite.Game;
using Pallasite.Game.Services;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The alignment (rank) as the client sees it: a tenth of it in the CharacterUpdate (the alignment field of the original's
/// TPacketGCCharacterUpdate) when that tenth changes, in the CharacterInfo of those who see the player, and saved.
/// </summary>
public sealed class AlignmentTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task KillingAMonster_RaisesANegativeAlignment_TheClientSeesIt_AndItIsSavedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, character) = await server.EnterGameAsync("alinhado", "Alinhado", ct);
        await using var _ = bot;
        var player = server.Player("Alinhado");
        var connection = (Connection)player.Connection;

        // like /set Alinhado align -10005
        await server.OnTheTickAsync(() => player.AddAlignment(-10005 - player.Alignment));
        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.RankPoints == -1000,
            HeadlessClient.DefaultTimeout, ct);

        // a level 1 dog: +7 for a negative alignment, −10005 + 7 = −9998, shown −999
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await TestServer.KillAsync(bot, player, dog, ct);
        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.RankPoints == -999,
            HeadlessClient.DefaultTimeout, ct);
        player.Alignment.Should().Be(-9998);

        // another player who comes near sees it too
        var (watcher, _) = await server.EnterGameAsync("observador", "Observador", ct);
        await using (watcher)
        {
            await watcher.WaitForAsync<CharacterInfo>(c => c.Name == "Alinhado" && c.RankPoints == -999,
                HeadlessClient.DefaultTimeout, ct);
        }

        await bot.ChatAsync("/logout", ct);
        await connection.Closing.WaitAsync(TestServer.ConditionTimeout, ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        using var scope = server.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<IPlayerManager>().GetPlayerAsync(character.Id);
        saved!.Alignment.Should().Be(-9998);
    }

    [Fact]
    public async Task TheZenBean_GivesBack500RankPoints_NeverPastZero_AndIsKeptWithoutANegativeRankAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, character) = await server.EnterGameAsync("feijao", "Feijao", ct);
        await using var _ = bot;
        var player = server.Player("Feijao");
        await server.OnTheTickAsync(() => player.AddAlignment(-8000 - player.Alignment)); // shown -800

        async Task EatAsync(int shown)
        {
            var bean = await server.GiveItemAsync(player, TestServer.ZenBean);
            var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.ZenBean, HeadlessClient.DefaultTimeout, ct);
            await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
            await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.RankPoints == shown, HeadlessClient.DefaultTimeout, ct);
            await server.WaitOnTheTickAsync(() => !player.Inventory.Items.Contains(bean), "the bean is used up", ct);
        }

        await EatAsync(-300);
        await EatAsync(0);
        player.Alignment.Should().Be(0, "300 were missing, not 500");

        var kept = await server.GiveItemAsync(player, TestServer.ZenBean);
        var keptSlot = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.ZenBean, HeadlessClient.DefaultTimeout, ct);
        var said = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Items.ZenBeanNotNeeded.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = keptSlot.Window, Position = keptSlot.Position }, ct);
        await said;
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(kept));
        player.Alignment.Should().Be(0);

        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        using var scope = server.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<IPlayerManager>().GetPlayerAsync(character.Id);
        saved!.Alignment.Should().Be(0);
    }

    [Fact]
    public async Task TwoZenBeansAtOnce_At300Short_EndAtZero_AndOneIsKeptAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("doisfeijoes", "DoisFeijoes", ct);
        await using var _ = bot;
        var player = (Pallasite.Game.World.Entities.PlayerEntity)server.Player("DoisFeijoes");
        await server.OnTheTickAsync(() => player.AddAlignment(-3000 - player.Alignment));
        var first = await server.GiveItemAsync(player, TestServer.ZenBean);
        var second = await server.GiveItemAsync(player, TestServer.ZenBean);

        // both started in one tick: the second before the first is written
        Task one = Task.CompletedTask, two = Task.CompletedTask;
        await server.OnTheTickAsync(() => (one, two) = (player.EatZenBeanAsync(first), player.EatZenBeanAsync(second)));
        await Task.WhenAll(one, two).WaitAsync(TestServer.ConditionTimeout, ct);

        await server.OnTheTickAsync(() =>
        {
            player.Alignment.Should().Be(0);
            player.Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.ZenBean);
        });
    }

    /// <summary>The rank of a real player in a real server raises the chance of the items of a kill by its step, and the setting turns it off</summary>
    [Fact]
    public async Task ThePositiveRank_RaisesTheChanceOfTheItemsOfAKill_AndTheSettingTurnsItOffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("rankdrop", "Rankdrop", ct);
        await using var _b = bot;
        var player = server.Player("Rankdrop");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        var drops = server.Services.GetRequiredService<IDropProvider>();
        var options = server.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Pallasite.Game.Extensions.GameOptions>>().Value.Drops;

        async Task<int> DeltaAsync(int alignment)
        {
            var delta = 0;
            await server.OnTheTickAsync(() =>
            {
                player.AddAlignment(alignment - player.Alignment);
                delta = drops.CalculateDropPercentages(player, dog).deltaPercentage;
            });
            return delta;
        }

        var neutral = await DeltaAsync(0);
        var chivalric = await DeltaAsync(120_000);
        var negative = await DeltaAsync(-120_000);
        options.RankBonus = false;
        try
        {
            var off = await DeltaAsync(120_000);
            off.Should().BeLessThan(chivalric);
        }
        finally
        {
            options.RankBonus = true;
        }

        chivalric.Should().BeGreaterThan(neutral, "the best rank adds 5 %");
        negative.Should().BeLessThan(chivalric).And.BeLessThan(neutral + neutral / 10, "a negative rank adds nothing");
    }

    /// <summary>The item of the original that makes the rank rise faster by kill, worn in a special place, doubles what a kill gives a negative rank (7 to 14)</summary>
    [Fact]
    public async Task TheFasterRankItem_WornInASpecialPlace_DoublesTheRiseOfAKillAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("veloz", "Veloz", ct);
        await using var _b = bot;
        var player = server.Player("Veloz");
        await server.GiveItemAsync(player, TestServer.FasterRankRing);
        var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.FasterRankRing, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.FasterRankRing && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => player.AddAlignment(-10005 - player.Alignment));
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        await TestServer.KillAsync(bot, player, dog, ct);
        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.RankPoints == -999, HeadlessClient.DefaultTimeout, ct);

        player.Alignment.Should().Be(-10005 + 14);
    }
}
