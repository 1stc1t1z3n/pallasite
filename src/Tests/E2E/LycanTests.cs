using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The Lycan as a class (docs/docs/Configuration/game.md, <c>Game:Lycan</c>): off unless the realm turns it on</summary>
public sealed class LycanTests
{
    [Fact]
    public async Task WithItOff_TheCreationIsRefused_AsAnyFailedOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        await server.CreateAccountAsync("lobo0");
        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "lobo0", TestServer.Password, cancellationToken: ct);
        await bot.SendAsync(new Empire { EmpireId = EEmpire.SHINSOO }, ct);

        await bot.SendAsync(new CreateCharacter { Slot = 0, Name = "Lobo0", Class = EPlayerClassGendered.LYCAN_MALE }, ct);
        (await bot.WaitForAsync<CreateCharacterFailure>(null, HeadlessClient.DefaultTimeout, ct)).Error.Should().Be(0);

        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking().AnyAsync(x => x.Name == "Lobo0", ct))
            .Should().BeFalse();
    }

    [Fact]
    public async Task ACharacterThatExists_StillEntersWithItOffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        await server.CreateAccountAsync("lobo1");
        uint id;
        await using (var first = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "lobo1", TestServer.Password, cancellationToken: ct))
        {
            id = (await first.CreateOrSelectCharacterAsync("Lobo1", EPlayerClassGendered.WARRIOR_MALE, ct)).Id;
        }

        await server.WaitForTheSessionToEndAsync("lobo1", ct);
        using (var scope = server.Services.CreateScope())
        {
            // as one made while the option was on
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(x => x.Id == id)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.PlayerClass, (byte)EPlayerClassGendered.LYCAN_MALE), ct);
        }

        await using var again = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "lobo1", TestServer.Password, cancellationToken: ct);
        again.Characters.CharacterList[0].Class.Should().Be(EPlayerClassGendered.LYCAN_MALE);
        await again.SendAsync(new SelectCharacter { Slot = 0 }, ct);
        await SingleSessionTests.WaitUntilCreatedAsync(server, id, ct);
    }

    /// <summary>A bot makes a Lycan, walks, has its points and growth, wears only what a Lycan may, and has no skill path yet</summary>
    [Fact]
    public async Task WithItOn_ABotMakesOne_WalksGrows_AndWearsOnlyWhatHeMayAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Lycan.Enabled = true };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lobo2", "Lobo2", ct, EPlayerClassGendered.LYCAN_MALE);
        await using var _b = bot;
        var player = server.Player("Lobo2");

        await server.OnTheTickAsync(() =>
        {
            (player.GetPoint(EPoint.ST), player.GetPoint(EPoint.HT), player.GetPoint(EPoint.DX), player.GetPoint(EPoint.IQ))
                .Should().Be((2u, 6u, 6u, 2u));
            (player.GetPoint(EPoint.MAX_HP), player.GetPoint(EPoint.MAX_SP)).Should().Be((600u + 40 * 6, 200u + 20 * 2));
            player.GetPoint(EPoint.ATTACK_GRADE).Should().Be(2u + 6 + 6 + 2); // twice the level, and HT, DX and IQ
        });
        (await bot.WalkAsync(cancellationToken: ct)).Should().BeTrue();

        // one level: 36 to 44 life and 18 to 22 spirit, drawn
        await server.OnTheTickAsync(() => player.AddPoint(EPoint.LEVEL, 1));
        await server.OnTheTickAsync(() =>
        {
            (player.Player.RandomHp, player.Player.RandomSp).Should().Match<(uint Hp, uint Sp)>(x => x.Hp >= 36 && x.Hp <= 44 && x.Sp >= 18 && x.Sp <= 22);
            player.AddPoint(EPoint.LEVEL, 9);
        });

        // a sword is closed to the shaman only: closed to him
        var sword = await server.GiveItemAsync(player, TestServer.Sword);
        await bot.SendAsync(new ItemUse { Window = sword.Window, Position = (ushort)sword.Position }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => player.Inventory.EquipmentWindow.Weapon.Should().BeNull());

        // no path: no skill of his is there yet, and none of another class is given
        await server.OnTheTickAsync(() =>
        {
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Player.SkillGroup.Should().Be(default(ESkillGroup));
        });
    }
}
