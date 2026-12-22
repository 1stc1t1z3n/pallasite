using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The life and the SP are kept with the character: leaving and coming back, or a warp (a new connection, so a new
/// load), does not heal. Before, every load put both at the maximum.
/// </summary>
public sealed class KeepLifeTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task ThreeHits_ThenARelogin_TheSameLifeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("ferido", "Ferido", ct);
        var player = server.Player("Ferido");
        await using (bot)
        {
            await HitAsync(player, 3);
            await server.OnTheTickAsync(() => player.Mana = 3);
            player.Health.Should().BeLessThan(player.GetPoint(EPoint.MAX_HP));
        }

        var (again, _) = await server.EnterGameAsync("ferido", "Ferido", ct);
        await using var __ = again;
        // what the old session had when it left (it no longer ticks)
        var (life, mana) = (player.Health, player.Mana);
        var back = server.Player("Ferido");
        back.Should().NotBeSameAs(player);
        (back.Health, back.Mana).Should().Be((life, mana));
        await again.WaitForAsync<CharacterPoints>(
            p => p.Points[(int)EPoint.HP] == (uint)life && p.Points[(int)EPoint.SP] == (uint)mana,
            HeadlessClient.DefaultTimeout, ct);
    }

    /// <summary>
    /// A warp is a new connection to the destination, which loads the row the warp saved (committed before the client
    /// gets the Warp): that row has the life. The load from a row is the relogin's, above.
    /// </summary>
    [Fact]
    public async Task ThreeHits_ThenAWarp_TheSavedRowHasTheLifeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, character) = await server.EnterGameAsync("viajante", "Viajante", ct);
        await using var _ = bot;
        var player = server.Player("Viajante");
        await HitAsync(player, 3);
        long life = 0, mana = 0;
        await server.OnTheTickAsync(() =>
        {
            player.Mana = 3;
            (life, mana) = (player.Health, player.Mana);
            player.Teleport(TestServer.StartX + 500, TestServer.StartY);
        });
        await bot.WaitForAsync<Warp>(null, HeadlessClient.DefaultTimeout, ct);

        using var scope = server.Services.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<IPlayerManager>().GetPlayerAsync(character.Id);
        (row!.Health, row.Mana).Should().Be((life, mana));
        life.Should().BeLessThan(player.GetPoint(EPoint.MAX_HP));
    }

    /// <summary>The staff command that heals (/r) is kept as well: the next login is full</summary>
    [Fact]
    public async Task HealedByTheStaff_ComesBackFullAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("curado", "Curado", ct);
        await using (bot)
        {
            var player = server.Player("Curado");
            await HitAsync(player, 3);
            await server.OnTheTickAsync(() => new ResetCommand().ExecuteAsync(new CommandContext(player)));
            player.Health.Should().Be(player.GetPoint(EPoint.MAX_HP));
        }

        var (again, _) = await server.EnterGameAsync("curado", "Curado", ct);
        await using var __ = again;
        var back = server.Player("Curado");
        back.Health.Should().Be(back.GetPoint(EPoint.MAX_HP));
    }

    /// <summary>
    /// Saved with more than the maximum it has at the next load (an item, an affect or a level less): clamped to it
    /// </summary>
    [Fact]
    public async Task SavedAboveTheMaximum_ComesBackAtTheMaximumAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("acima", "Acima", ct);
        await using (bot)
        {
            var player = server.Player("Acima");
            await server.OnTheTickAsync(() =>
                (player.Health, player.Mana) = (player.GetPoint(EPoint.MAX_HP) + 5000, player.GetPoint(EPoint.MAX_SP) + 5000));
        }

        var (again, _) = await server.EnterGameAsync("acima", "Acima", ct);
        await using var __ = again;
        var back = server.Player("Acima");
        (back.Health, back.Mana).Should().Be((back.GetPoint(EPoint.MAX_HP), back.GetPoint(EPoint.MAX_SP)));
    }

    /// <summary>
    /// Saved with a life that only an affect's maximum holds: the affect is back before the life is clamped, so the life
    /// is the same. A new character starts full.
    /// </summary>
    [Fact]
    public async Task SavedUnderAnAffectThatRaisesTheMaximum_TheSameLifeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const uint buff = 94; // a skill's affect: it is saved
        var (bot, _) = await server.EnterGameAsync("forte", "Forte", ct);
        var player = (PlayerEntity)server.Player("Forte");
        await using (bot)
        {
            player.Health.Should().Be(player.GetPoint(EPoint.MAX_HP), "a new character starts full");
            player.Mana.Should().Be(player.GetPoint(EPoint.MAX_SP));
            await server.OnTheTickAsync(() =>
            {
                player.AddAffect(buff, EApplyType.MAX_HP, 1000, 0, 600, 0);
                player.Health = player.GetPoint(EPoint.MAX_HP) - 10; // above the maximum without the affect
            });
        }

        var (again, _) = await server.EnterGameAsync("forte", "Forte", ct);
        await using var __ = again;
        var back = (PlayerEntity)server.Player("Forte");
        back.HasAffect(buff).Should().BeTrue();
        back.Health.Should().Be(player.Health).And.Be(back.GetPoint(EPoint.MAX_HP) - 10);
    }

    /// <summary>Who leaves dead comes back alive and full, at the place of the death: the rule from before</summary>
    [Fact]
    public async Task LeftDead_ComesBackFullAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("morto", "Morto", ct);
        await using (bot)
        {
            var player = server.Player("Morto");
            await server.OnTheTickAsync(() => new KillCommand().ExecuteAsync(
                new CommandContext<KillCommandOptions>(player, new KillCommandOptions { Player = "Morto" })));
            player.Dead.Should().BeTrue();
        }

        var (again, _) = await server.EnterGameAsync("morto", "Morto", ct);
        await using var __ = again;
        var back = server.Player("Morto");
        back.Dead.Should().BeFalse();
        (back.Health, back.Mana).Should().Be((back.GetPoint(EPoint.MAX_HP), back.GetPoint(EPoint.MAX_SP)));
    }

    /// <summary>Hits from a dog that is on no map: it hits when told, and no AI of its own hits again</summary>
    private async Task HitAsync(IPlayerEntity player, int hits)
    {
        var dog = new MonsterEntity(server.Services.GetRequiredService<IMonsterManager>(),
            server.Services.GetRequiredService<IDropProvider>(), server.Services.GetRequiredService<IAnimationManager>(),
            server.Services, player.Map!, server.Services.GetRequiredService<ILogger<TestServer>>(), TestServer.WildDog,
            player.PositionX + 100, player.PositionY);
        for (var i = 0; i < hits; i++) await server.OnTheTickAsync(() => dog.Attack(player));
    }
}
