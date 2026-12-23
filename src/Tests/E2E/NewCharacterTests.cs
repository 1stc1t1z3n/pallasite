using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

public sealed class NewCharacterTests
{
    /// <summary>A new character starts with the first weapon of its class, worn, written in the same transaction as the character itself</summary>
    [Fact]
    public async Task ANewWarrior_StartsWithItsWeaponWorn_AndItIsSavedWithTheCharacterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => { o.NewCharacter.Enabled = true; o.NewCharacter.Items["Warrior"] = [new StartItem(TestServer.Sword, 1, EquipmentSlot.WEAPON)]; } };
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("novato", "Novato", ct, EPlayerClassGendered.WARRIOR_MALE);
        await using var _ = bot;
        var player = server.Player("Novato");

        player.Inventory.EquipmentWindow.Weapon.Should().NotBeNull("the sword of the class is worn from the first second");
        player.Inventory.EquipmentWindow.Weapon!.ItemId.Should().Be(TestServer.Sword);

        using var scope = server.Services.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<GameDbContext>().Items.AsNoTracking()
            .Where(i => i.PlayerId == character.Id).ToListAsync(ct);
        rows.Should().ContainSingle(i => i.ItemId == TestServer.Sword && i.Position == 180 + 4, "the weapon slot, after the 180 cells of the bag");
    }

    /// <summary>With the kit off a new character starts with nothing, as before</summary>
    [Fact]
    public async Task WithTheKitOff_ANewCharacterStartsEmptyHandedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("vazio", "Vazio", ct, EPlayerClassGendered.WARRIOR_MALE);
        await using var _b = bot;

        server.Player("Vazio").Inventory.EquipmentWindow.Weapon.Should().BeNull();
    }
}
