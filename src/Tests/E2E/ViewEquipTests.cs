using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>S2-134: staff look at what a player wears; for everybody else the command is closed</summary>
public sealed class ViewEquipTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private static readonly Guid Helpers = Guid.NewGuid(); // any group that is not the operators'

    private static Task<ChatOutcoming> ToldAsync(HeadlessClient bot, Text text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt), Timeout, ct);

    [Fact]
    public async Task Staff_SeesWhatAPlayerWears_ThePlayerIsNotTold_AndTheLogHasTheLineAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (staff, me) = await server.EnterGameAsync("olheiro", "Olheiro", ct);
        await using var _ = staff;
        var (bot, _) = await server.EnterGameAsync("vestido", "Vestido", ct);
        await using var __ = bot;
        var worn = (PlayerEntity)server.Player("Vestido");
        await server.GiveItemAsync(worn, TestServer.Sword, i => (i.Sockets[1], i.Attributes[2]) = (28430, new ItemAttribute(1, 1500)));
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = sword.Window, Position = sword.Position }, ct);
        await server.WaitOnTheTickAsync(() => worn.Inventory.EquipmentWindow.Weapon is not null, "the sword worn", ct);
        await server.OnTheTickAsync(() => server.Player("Olheiro").Groups.Add(PermGroup.OperatorGroup));
        await bot.SyncAsync(ct);
        var before = bot.PacketLog.Count;

        foreach (var target in new[] { "Vestido", worn.Vid.ToString(System.Globalization.CultureInfo.InvariantCulture) })
        {
            await staff.ChatAsync($"/view_equip {target}", ct);
            var seen = await staff.WaitForAsync<ViewEquip>(null, Timeout, ct);

            seen.Vid.Should().Be(worn.Vid);
            var place = seen.Items[(int)EquipmentSlot.WEAPON];
            (place.ItemId, place.Count, place.Sockets[1], place.Bonuses[2].BonusId, place.Bonuses[2].Value).Should().Be((TestServer.Sword, (byte)1, 28430, (byte)1, (short)1500));
            seen.Items.Count(i => i.ItemId != 0).Should().Be(1);
        }

        await staff.ChatAsync("/view_equip Ninguem", ct);
        await ToldAsync(staff, Texts.Gm.TargetNotFound, ct);

        await bot.SyncAsync(ct);
        bot.PacketLog.Skip(before).Where(e => !e.Sent).Should().NotContain(e => e.Packet is ViewEquip)
            .And.NotContain(e => e.Packet is ChatOutcoming && ((ChatOutcoming)e.Packet).Message.Contains("Olheiro", StringComparison.Ordinal));

        var rows = await LoggedAsync(me.Id, 3, ct);
        rows.Select(r => r.Detail).Should().Equal("Vestido: looked at what he wears", "Vestido: looked at what he wears", null);
        rows[2].Target.Should().Be("Ninguem");
    }

    private async Task<List<(string? Target, string? Detail)>> LoggedAsync(uint staff, int lines, CancellationToken ct)
    {
        List<GmCommandLogEntry> rows = [];
        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            rows = await scope.ServiceProvider.GetRequiredService<GameDbContext>().GmCommandLog.AsNoTracking()
                .Where(x => x.PlayerId == staff && x.Command == "view_equip").OrderBy(x => x.Id).ToListAsync(ct);
            return rows.Count >= lines;
        }, "the lines in the command log", ct);
        return rows.ConvertAll(x => (x.Target, x.Detail));
    }

    [Fact]
    public async Task APlayerMayNotLook_AndAHiddenStaffMemberAboveIsNobodyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("curioso", "Curioso", ct);
        await using var _ = bot;
        var (above, _) = await server.EnterGameAsync("chefe", "Chefe", ct);
        await using var __ = above;
        var (low, high) = ((PlayerEntity)server.Player("Curioso"), (PlayerEntity)server.Player("Chefe"));

        await bot.ChatAsync("/view_equip Chefe", ct);
        await ToldAsync(bot, CommandTexts.NoPermission, ct);

        // a group below the operators' that has the command
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.PermissionGroups.Add(new PermGroup { Id = Helpers, Name = "Helpers", Permissions = [new PermAuth { Id = Guid.NewGuid(), GroupId = Helpers, Command = "view_equip" }] });
            await db.SaveChangesAsync(ct);
        }

        await server.Services.GetRequiredService<ICommandManager>().ReloadAsync(ct);
        await server.OnTheTickAsync(() =>
        {
            low.Groups.Add(Helpers);
            high.Groups.Add(PermGroup.OperatorGroup);
            high.ToggleWatching();
        });
        // by his name and by his number: the same answer, and the log keeps what was typed and not who it was
        var number = high.Vid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var target in new[] { "Chefe", number })
        {
            await bot.ChatAsync($"/view_equip {target}", ct);
            await ToldAsync(bot, Texts.Gm.TargetNotFound, ct);
        }

        bot.PacketLog.Should().NotContain(e => e.Packet is ViewEquip);
        (await LoggedAsync(low.Player.Id, 3, ct)).Should().Equal((null, "permission"), ("Chefe", null), (number, null));

        await server.OnTheTickAsync(() => high.ToggleWatching()); // in the open again: anybody of the staff may look
        await bot.ChatAsync("/view_equip Chefe", ct);
        (await bot.WaitForAsync<ViewEquip>(null, Timeout, ct)).Vid.Should().Be(high.Vid);
    }
}
