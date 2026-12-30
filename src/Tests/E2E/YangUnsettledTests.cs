using System.Data.Common;
using System.Globalization;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The session ends when the outcome of a yang write is not known in time (a unit held open, and a wait of one second)</summary>
public sealed class YangUnsettledTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task APickupThatWaitsTooLong_EndsTheSession_AndThePileIsPickedUpOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, player, gold) = await RicoAsync(server, ct);
        await using var _ = bot;
        await server.OnTheTickAsync(() => player.Map!.AddGroundItem(new ItemInstance { ItemId = 1 }, player.PositionX, player.PositionY, 1000));
        var pile = await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == 1, Timeout, ct);

        await server.OnTheTickAsync(player.BeginYang);
        var busy = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Market.Busy.Format(Language.Pt), Timeout, ct);
        await bot.SendAsync(new ItemDrop { Gold = 500 }, ct); // a drop does not wait: it is refused, and nothing moves
        await busy;
        await bot.SendAsync(new ItemPickup { Vid = pile.Vid }, ct);

        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Rico") is null, "the session ends", ct);
        var (again, back, had) = await RicoAsync(server, ct);
        await using var __ = again;
        had.Should().Be(gold, "nothing was dropped and nothing picked up");
        var still = await again.WaitForAsync<GroundItemAdd>(g => g.ItemId == 1, Timeout, ct);
        still.Vid.Should().Be(pile.Vid, "the one pile, still on the ground");
        await again.SendAsync(new ItemPickup { Vid = still.Vid }, ct);
        await server.WaitOnTheTickAsync(() => back.GetPoint(EPoint.GOLD) == gold + 1000, "picked up once", ct);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWarpOrALogoutThatWaitsTooLong_EndsTheSession_WithNoWarpAsync(bool warp)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, player, gold) = await RicoAsync(server, ct);
        await using var _ = bot;
        var x = player.PositionX;

        await server.OnTheTickAsync(() =>
        {
            player.BeginYang();
            if (warp) player.Teleport(player.PositionX + 3000, player.PositionY);
        });
        if (!warp) await bot.DisposeAsync();

        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Rico") is null, "the session ends", ct);
        if (warp) bot.PacketLog.Should().NotContain(e => e.Packet is Warp);
        var (again, back, had) = await RicoAsync(server, ct); // the account is free: the logout ran all its steps
        await using var __ = again;
        had.Should().Be(gold);
        back.PositionX.Should().Be(x);
    }

    /// <summary>
    /// The pick-up's own write is held, the session ends, he selects again, and only then comes the answer. The selection waits for it: written,
    /// he has the yang and the pile is gone; refused, the pile lies there again and his purse is as before. Alone he ends it by leaving (his own
    /// next packet waits for the pick-up); in a party, where the held write is his share of her pick-up, by needing its answer (a second pile)
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnAnswerThatComesAfterTheSessionEnded_CreditsOnceOrLeavesThePileAsync(bool party, bool refused)
    {
        var ct = TestContext.Current.CancellationToken;
        var hold = new HeldPurseWrite();
        await using var server = new TestServer { ReplaceServices = s => s.AddSingleton<IInterceptor>(hold) };
        await server.InitializeAsync();
        server.Services.GetRequiredService<WriteBehindQueue>().RetryBaseDelay = TimeSpan.FromMilliseconds(20); // a refused write is tried again first
        var (bot, rico, _) = await RicoAsync(server, ct);
        await using var __ = bot;
        const uint gold = 100; // not what her purse gets to: the held write and the refused one are his alone
        await server.OnTheTickAsync(() => rico.AddPoint(EPoint.GOLD, (int)gold - (int)rico.GetPoint(EPoint.GOLD)));

        // alone, Rico picks up; in a party, Ana picks up and Rico's share is the one held
        var (picker, pickerEntity, pickerGold) = (bot, rico, gold);
        if (party)
        {
            picker = (await server.EnterGameAsync("ana", "Ana", ct)).Bot;
            pickerEntity = (PlayerEntity)server.Player("Ana");
            pickerGold = await server.ReadAsync(() => pickerEntity.GetPoint(EPoint.GOLD));
            await picker.WaitForAsync<SpawnCharacter>(c => c.Vid == rico.Vid, Timeout, ct);
            await picker.SendAsync(new PartyInviteRequest { Vid = rico.Vid }, ct);
            await bot.WaitForAsync<PartyInvite>(p => p.LeaderVid == pickerEntity.Vid, Timeout, ct);
            await bot.SendAsync(new PartyInviteAnswer { LeaderVid = pickerEntity.Vid, Accept = 1 }, ct);
            await picker.WaitForAsync<PartyLink>(p => p.Pid == rico.Player.Id, Timeout, ct);
        }

        await using var ___ = picker;
        var share = party ? 500u : 1000u;
        if (refused)
        {
            await using var scope = server.Services.CreateAsyncScope();
            var sql = string.Create(CultureInfo.InvariantCulture,
                $"CREATE TRIGGER refuse_purse BEFORE UPDATE ON Players WHEN NEW.Gold = {gold + share} BEGIN SELECT RAISE(ABORT, 'refused'); END;");
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync(sql, ct);
        }

        await server.OnTheTickAsync(() =>
        {
            if (party) rico.TookPart();
            pickerEntity.Map!.AddGroundItem(new ItemInstance { ItemId = 1 }, pickerEntity.PositionX, pickerEntity.PositionY, 1000);
        });
        var pile = await picker.WaitForAsync<GroundItemAdd>(g => g.ItemId == 1, Timeout, ct);
        hold.Purse = gold + share;
        await picker.SendAsync(new ItemPickup { Vid = pile.Vid }, ct);
        await hold.Reached.WaitAsync(Timeout, ct);

        if (party)
        {
            await server.OnTheTickAsync(() => rico.Map!.AddGroundItem(new ItemInstance { ItemId = 1 }, rico.PositionX, rico.PositionY, 7));
            var second = await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == 1 && g.Vid != pile.Vid, Timeout, ct);
            await bot.SendAsync(new ItemPickup { Vid = second.Vid }, ct);
        }
        else
        {
            await bot.DisposeAsync();
        }

        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Rico") is null, "the session ends", ct);

        var relog = RicoAsync(server, ct);
        await Task.Delay(TimeSpan.FromSeconds(2), ct);
        relog.IsCompleted.Should().BeFalse("the selection waits for what is queued");
        hold.Release();
        var (again, back, had) = await relog;
        await using var ____ = again;

        had.Should().Be(refused ? gold : gold + share, "credited once, or not at all");
        if (party)
            await server.WaitOnTheTickAsync(() => pickerEntity.GetPoint(EPoint.GOLD) == pickerGold + 500, "her half is hers", ct);
        var lying = await server.ReadAsync(() => back.Map!.Entities.OfType<GroundItem>().Where(g => g.Item.ItemId == 1).Select(g => g.Amount).Order().ToArray());
        uint[] left = party ? [7u] : [];
        lying.Should().Equal(refused ? [.. left, share] : left, "the yang is in one place only");
    }

    /// <summary>Holds the write of the player row that carries <see cref="Purse"/>, in the write queue, until released</summary>
    private sealed class HeldPurseWrite : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public uint? Purse { get; set; }

#pragma warning disable VSTHRD003 // the test waits for its own signal
        public Task Reached => _reached.Task;
#pragma warning restore VSTHRD003

        public void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            await HoldAsync(command, cancellationToken);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await HoldAsync(command, cancellationToken);
            return result;
        }

        private async Task HoldAsync(DbCommand command, CancellationToken token)
        {
            if (Purse is not { } purse || !command.CommandText.Contains("UPDATE \"Players\"", StringComparison.Ordinal) ||
                !command.Parameters.Cast<DbParameter>().Any(p => Convert.ToString(p.Value, CultureInfo.InvariantCulture) == purse.ToString(CultureInfo.InvariantCulture)))
                return;
            _reached.TrySetResult();
#pragma warning disable VSTHRD003 // the test's own gate
            await _released.Task.WaitAsync(token);
#pragma warning restore VSTHRD003
        }
    }

    private static async Task<(HeadlessClient Bot, PlayerEntity Player, uint Gold)> RicoAsync(TestServer server, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync("rico", "Rico", ct);
        var player = (PlayerEntity)server.Player("Rico");
        var gold = await server.ReadAsync(() =>
        {
            player.YangWaitSeconds = 1;
            return player.GetPoint(EPoint.GOLD);
        });
        return (bot, player, gold);
    }
}
