using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The ticket of the Stable Boy goes with him over a login, and the yang it took reaches the client at once</summary>
public sealed class HorseTicketJourneyTests
{
    [Fact]
    public async Task ATicket_GoesWithHimOverALogin_OnFoot_WithNoSecondChargeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => (o.Horse.StableBoyVnum, o.Horse.TicketSeconds) = (TestServer.WildDog, 120) };
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("journey", "Journey", ct);
        var player = (PlayerEntity)server.Player("Journey");
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 20;
            player.SetPoint(EPoint.GOLD, 5_000);
        });
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);

        var yang = bot.WaitForAsync<CharacterPointChange>(c => c.Type == (byte)EPoint.GOLD && c.Value == 3_000, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await yang; // the client shows the new yang without a login
        player.MountVnum.Should().NotBe(0u);

        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            var saved = await scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>().GetAffectsAsync(character.Id);
            return server.World.GetPlayer("Journey") is null && saved.Any(a => a.Type == PlayerEntity.HiredHorseRow);
        }, "the ticket was saved at the logout", ct);
        await server.WaitForTheSessionToEndAsync("journey", ct);

        var (again, _) = await server.EnterGameAsync("journey", "Journey", ct);
        await using var _a = again;
        var back = (PlayerEntity)server.Player("Journey");
        await server.OnTheTickAsync(() =>
        {
            back.MountVnum.Should().Be(0u, "he arrives on foot");
            back.Hired.Should().BeTrue("the time that was left goes on");
        });
        var rides = again.WaitForAsync<CharacterUpdate>(u => u.Vid == back.Vid && u.MountVnum == 20101u, HeadlessClient.DefaultTimeout, ct);
        await again.ChatAsync("/user_horse_ride", ct); // the key, until the time ends
        await rides;
        back.Player.Gold.Should().Be(3_000u, "no second charge");
    }
}
