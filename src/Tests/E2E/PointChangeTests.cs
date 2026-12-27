using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// S2-77: a hit on a player sends only its life (CharacterPointChange, 17 bytes) instead of all the points (1 KB). The
/// bot sees its life go down by each hit, and the next login shows the life the server has.
/// </summary>
public sealed class PointChangeTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task EachHit_SendsTheNewLife_AndARelogShowsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("ferido", "Ferido", ct);
        long life;
        await using (bot)
        {
            var player = server.Player("Ferido");
            // a dog that is on no map: it hits when told, and its AI never does
            var dog = new MonsterEntity(server.Services.GetRequiredService<IMonsterManager>(),
                server.Services.GetRequiredService<IDropProvider>(),
                server.Services.GetRequiredService<IAnimationManager>(), server.Services, player.Map!,
                server.Services.GetRequiredService<ILogger<TestServer>>(), TestServer.WildDog, player.PositionX + 100,
                player.PositionY);

            life = player.Health;
            for (var hit = 0; hit < 3; hit++)
            {
                var before = life;
                await server.OnTheTickAsync(() =>
                {
                    dog.Attack(player);
                    life = player.Health;
                });
                var after = life;
                var change = await bot.WaitForAsync<CharacterPointChange>(
                    p => p.Type == (byte)EPoint.HP && p.Value == (int)after, HeadlessClient.DefaultTimeout, ct);
                change.Amount.Should().Be((int)(after - before), "the hit's damage");
                change.Vid.Should().Be(player.Vid);
            }

            await server.OnTheTickAsync(() => life.Should().BeLessThan(player.GetPoint(EPoint.MAX_HP), "the dog hurt it"));
        }

        var (again, _) = await server.EnterGameAsync("ferido", "Ferido", ct);
        await using var _ = again;
        // the load starts at full life for now (PlayerEntity's load: the life is not kept between sessions); what
        // matters here is that the client is told the life the server has
        var seen = await again.WaitForAsync<CharacterPoints>(null, HeadlessClient.DefaultTimeout, ct);
        seen.Points[(int)EPoint.HP].Should().Be((uint)server.Player("Ferido").Health);
    }

    /// <summary>
    /// A kill sends the experience alone (CharacterPointChange) and not all the points: the bot's bar follows the
    /// server's experience, kill after kill
    /// </summary>
    [Fact]
    public async Task EachKill_SendsTheNewExperienceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("cacador", "Cacador", ct);
        await using var _ = bot;
        var player = server.Player("Cacador");
        for (var kill = 0; kill < 3; kill++)
        {
            uint experience = 0;
            await server.OnTheTickAsync(() =>
            {
                // a dog on no map: dies from one hit and gives its experience
                var dog = new MonsterEntity(server.Services.GetRequiredService<IMonsterManager>(),
                    server.Services.GetRequiredService<IDropProvider>(),
                    server.Services.GetRequiredService<IAnimationManager>(), server.Services, player.Map!,
                    server.Services.GetRequiredService<ILogger<TestServer>>(), TestServer.WildDog, player.PositionX + 100,
                    player.PositionY) { Health = 1 };
                dog.Damage(player, EDamageType.NORMAL, 10);
                experience = player.GetPoint(EPoint.EXPERIENCE);
            });

            experience.Should().BeGreaterThan(0, "a wild dog gives experience");
            var change = await bot.WaitForAsync<CharacterPointChange>(
                p => p.Type == (byte)EPoint.EXPERIENCE && p.Value == (int)experience, HeadlessClient.DefaultTimeout, ct);
            change.Vid.Should().Be(player.Vid);
        }
    }
}
