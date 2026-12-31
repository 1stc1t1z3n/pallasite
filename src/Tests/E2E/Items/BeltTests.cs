using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.QuickBar;
using Pallasite.Game.Packets.General;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Belts (docs/design/items/belts.md): a bot wears one, keeps a potion in its bag, drinks from it, logs back in; and with belts off nothing of it works</summary>
public sealed class BeltTests
{
    private const ushort Worn = 180 + 26, Cell = 242, SecondCell = 243;

    [Fact]
    public async Task ABotWearsABelt_DrinksFromItsBag_AndFindsItAfterLoggingBackInAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Belts = true };
        await server.InitializeAsync();
        Guid belt, spare;
        var (bot, _) = await server.EnterGameAsync("cintos", "Cintos", ct);
        await using (bot)
        {
            var player = server.Player("Cintos");
            var item = await server.GiveItemAsync(player, TestServer.Belt);
            var drunk = await server.GiveItemAsync(player, TestServer.QuickPotion);
            var kept = await server.GiveItemAsync(player, TestServer.QuickPotion);
            (belt, spare) = (item.Id, kept.Id);

            await bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct);
            await MoveAsync(bot, drunk, Cell, ct);
            await MoveAsync(bot, kept, SecondCell, ct);
            await bot.SendAsync(new QuickBarAdd { Position = 0, Slot = new QuickSlot { Type = 1, Position = (byte)Cell } }, ct);
            await bot.SyncAsync(ct);
            (await server.ReadAsync(() => (Id(player, Worn), Id(player, Cell), Id(player, SecondCell)))).Should().Be((belt, drunk.Id, spare));

            await server.OnTheTickAsync(() => player.Health = 1);
            await bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = Cell }, ct);
            await server.WaitOnTheTickAsync(() => Id(player, Cell) is null, "the potion was drunk from the belt", ct);
            (await server.ReadAsync(() => player.Health)).Should().BeGreaterThan(1);

            // the second cell still holds one: the belt stays on
            await bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = Worn }, ct);
            await bot.SyncAsync(ct);
            (await server.ReadAsync(() => Id(player, Worn))).Should().Be(belt);
        }

        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Cintos") is null, "he left", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (again, _) = await server.EnterGameAsync("cintos", "Cintos", ct);
        await using var _ = again;
        await again.SyncAsync(ct);

        var back = server.Player("Cintos");
        (await server.ReadAsync(() => (Id(back, Worn), Id(back, SecondCell)))).Should().Be((belt, spare));
    }

    [Fact]
    public async Task WithBeltsOff_ABeltIsNotWornAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("semcinto", "Semcinto", ct);
        await using var _ = bot;
        var player = server.Player("Semcinto");
        var item = await server.GiveItemAsync(player, TestServer.Belt);
        var potion = await server.GiveItemAsync(player, TestServer.QuickPotion);
        var (at, potionAt) = (item.Position, potion.Position);

        await bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct);
        await MoveAsync(bot, potion, Cell, ct);
        await bot.SyncAsync(ct);

        (await server.ReadAsync(() => (item.Position, potion.Position, Id(player, Worn), Id(player, Cell)))).Should()
            .Be((at, potionAt, (Guid?)null, (Guid?)null));
    }

    private static Guid? Id(IPlayerEntity player, ushort position) => player.GetItem(WindowType.INVENTORY, position)?.Id;

    private static Task MoveAsync(HeadlessClient bot, ItemInstance item, ushort to, CancellationToken ct) =>
        bot.SendAsync(new ItemMove
        {
            FromWindow = item.Window, FromPosition = (ushort)item.Position, ToWindow = WindowType.INVENTORY, ToPosition = to, Count = item.Count,
        }, ct);
}
