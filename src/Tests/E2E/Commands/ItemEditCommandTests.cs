using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace E2E;

/// <summary>The staff commands on items: /socketitem, /set_socket, /add_socket, /add_attr, /change_attr and /polyitem</summary>
public sealed class ItemEditCommandTests
{
    [Fact]
    public async Task TheStaffChangesAnItemOfTheirBag_AndAPlayerCannotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (staff, _) = await server.EnterGameAsync("chefe3", "Chefe", ct);
        await using var _s = staff;

        foreach (var line in new[] { "/socketitem 10 1", "/set_socket 0 0 1", "/add_socket 0", "/add_attr 0", "/change_attr 0", "/polyitem 101" })
        {
            await staff.ChatAsync(line, ct);
            await SaysAsync(staff, CommandTexts.NoPermission.Format(Language.Pt), ct);
        }

        await server.OnTheTickAsync(() => server.Player("Chefe").Groups.Add(PermGroup.OperatorGroup));
        var tables = server.Services.GetRequiredService<ItemAttributeTables>();
        await server.OnTheTickAsync(() => tables.Normal = [new ItemAttributeRow((byte)EApplyType.MAX_HP, 100, [100, 200, 300, 400, 500], [5, 5, 5, 5, 5, 5, 5, 5])]);

        async Task RunAsync(string line, string answer)
        {
            await staff.ChatAsync(line, ct);
            await SaysAsync(staff, answer, ct);
        }

        var changed = Texts.Gm.ItemChanged.Format(Language.Pt);
        var refused = Texts.Gm.ItemNotChangeable.Format(Language.Pt);
        await RunAsync("/set_socket 44 0 1", Texts.Gm.ItemCellEmpty.Format(Language.Pt, 44));
        await RunAsync("/add_socket 44", Texts.Gm.ItemCellEmpty.Format(Language.Pt, 44));
        await RunAsync("/add_attr 9999", Texts.Gm.ItemCellEmpty.Format(Language.Pt, 9999));
        await RunAsync("/change_attr -1", Texts.Gm.ItemCellEmpty.Format(Language.Pt, -1));
        await RunAsync("/polyitem 999999", Texts.Gm.MonsterUnknown.Format(Language.Pt));

        await RunAsync("/socketitem 999999", Texts.Gm.ItemNotFound.Format(Language.Pt));
        await staff.ChatAsync($"/socketitem {TestServer.Sword} 2", ct);
        var cell = -1;
        ItemInstance Item() => server.Player("Chefe").GetItem(WindowType.INVENTORY, (ushort)cell)!;
        await server.WaitOnTheTickAsync(() =>
        {
            var player = (PlayerEntity)server.Player("Chefe");
            cell = Enumerable.Range(0, (int)player.Inventory.Size).Cast<int?>().FirstOrDefault(i => player.GetItem(WindowType.INVENTORY, (ushort)i!.Value)?.ItemId == TestServer.Sword) ?? -1;
            return cell >= 0;
        }, "the sword in the bag", ct);
        await server.OnTheTickAsync(() => Item().Sockets.Should().Equal(1, 1, 0));
        await server.OnTheTickAsync(() => (Item().Sockets, Item().Attributes) = (new int[3], new ItemAttribute[7]));

        await RunAsync($"/change_attr {cell}", refused); // no bonus to change
        await RunAsync($"/set_socket {cell} 3 1", Texts.Gm.ValueInvalid.Format(Language.Pt));
        // a held item (a write of it in flight) is not touched, nor is a stack given sockets
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Chefe")).Bag.Mark(Item()));
        await RunAsync($"/add_socket {cell}", Texts.Gm.ItemBusy.Format(Language.Pt));
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Chefe")).Bag.Unmark(Item()));
        await server.OnTheTickAsync(() => Item().Count = 2);
        await RunAsync($"/set_socket {cell} 1 28030", refused);
        await server.OnTheTickAsync(() => Item().Count = 1);
        await RunAsync($"/add_socket {cell}", changed);
        await RunAsync($"/set_socket {cell} 1 28030", changed);
        await server.OnTheTickAsync(() => Item().Sockets.Should().Equal(1, 28030, 0));
        await RunAsync($"/add_attr {cell}", changed);
        await server.OnTheTickAsync(() => Item().Attributes[0].Type.Should().Be((byte)EApplyType.MAX_HP));
        await RunAsync($"/change_attr {cell}", changed);
        await server.OnTheTickAsync(() => Item().Attributes[1].Type.Should().Be(0));

        await TestServer.WaitUntilAsync(async () => (await GmCommandChangeTests.LinesAsync(server, ct)).Exists(l => (l.Detail ?? "").StartsWith($"Chefe: item {TestServer.Sword} bonuses drawn anew: MAX_HP ")), "the last line", ct);
        var lines = await GmCommandChangeTests.LinesAsync(server, ct);
        lines.Should().Contain(l => l.Detail == $"Chefe: item {TestServer.Sword} socket 1: 0 -> 28030");
        lines.Count(l => l.Result == GmCommandResult.REFUSED).Should().Be(6);
    }

    private static Task<ChatOutcoming> SaysAsync(Client bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text, TestServer.ConditionTimeout, ct);
}
