using System.Data.Common;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Core.Models;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Core.Networking;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using GuildMember = Pallasite.Game.Persistence.Entities.Guilds.GuildMember;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The guild's money (docs/design/guild-land.md): any member deposits, only the owner withdraws</summary>
public sealed class GuildMoneyTests
{
    private const uint Yang = 10_000;

    /// <summary>Holds the next transaction that starts once armed (or the commit of the next unit of guild money), or fails after the next commit</summary>
    private sealed class Writes : DbTransactionInterceptor
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Arm;
        public int ArmUnit;
        public Func<Task>? AfterCommit;

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref Arm, 0) == 1) await HoldAsync();
            return result;
        }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        {
            // the unit itself, whatever else the queue writes before it
            if (ArmUnit == 1 && eventData.Context!.ChangeTracker.Entries<GuildMoneyMove>().Any() && Interlocked.Exchange(ref ArmUnit, 0) == 1)
                await HoldAsync();
            return result;
        }

        private async Task HoldAsync()
        {
            Held.SetResult();
#pragma warning disable VSTHRD003 // the test completes it
            await Release.Task.WaitAsync(TestServer.ConditionTimeout); // never for ever: a test that failed did not release
#pragma warning restore VSTHRD003
        }

        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref AfterCommit, null) is { } after) await after();
        }
    }

    private static TestServer NewServer(Writes? writes = null, uint most = 2_000_000_000, uint warning = 100_000_000) => new()
    {
        GameSettings = o =>
        {
            o.Guild.DonationCommandSeconds = 0;
            o.Guild.MaxMoney = most;
            o.Guild.MoneyWarningYang = warning;
        },
        ReplaceServices = services =>
        {
            if (writes is not null) services.AddSingleton<IInterceptor>(writes);
        }
    };

    /// <summary>A character in the game with <see cref="Yang"/></summary>
    private static async Task<(HeadlessClient Bot, uint Id)> EnterAsync(TestServer server, string name, CancellationToken ct)
    {
        var (bot, character) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        await server.OnTheTickAsync(() => server.Player(name).SetPoint(EPoint.GOLD, Yang));
        return (bot, character.Id);
    }

    private static async Task<uint> FoundAsync(TestServer server, string guild, string leader, CancellationToken ct, params string[] members)
    {
        var player = server.Player(leader);
        GuildData founded;
        using (var scope = server.Services.CreateScope())
        {
            founded = await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync(guild, player.Player.Id, ct);
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            foreach (var member in members)
            {
                db.GuildMembers.Add(new GuildMember { GuildId = founded.Id, PlayerId = server.Player(member).Player.Id, RankPosition = GuildRank() });
            }

            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(async () =>
        {
            foreach (var name in members.Append(leader)) await server.Player(name).RefreshGuildAsync();
        });
        return founded.Id;

        static byte GuildRank() => 15;
    }

    /// <summary>The guild's money and a player's yang, as the database has them</summary>
    private static async Task<(uint Guild, uint Player)> RowsAsync(TestServer server, uint guild, uint player)
    {
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return (await db.Guilds.AsNoTracking().Where(x => x.Id == guild).Select(x => x.Gold).SingleAsync(),
            await db.Players.AsNoTracking().Where(x => x.Id == player).Select(x => x.Gold).SingleAsync());
    }

    private static Task<ChatOutcoming> HearsAsync(HeadlessClient bot, Text text, CancellationToken ct, params object[] args) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt, args), HeadlessClient.DefaultTimeout, ct);

    [Fact]
    public async Task AMemberDeposits_TheLeaderWithdraws_AndTheMoneyIsStillThereAfterARestartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer(warning: 1000);
        await server.InitializeAsync();
        var (leader, leaderId) = await EnterAsync(server, "Cofre1", ct);
        var (member, memberId) = await EnterAsync(server, "Cofre2", ct);
        await using var _ = leader;
        await using var __ = member;
        var guild = await FoundAsync(server, "Cofre", "Cofre1", ct, "Cofre2");
        await server.OnTheTickAsync(() => server.Player("Cofre1").Groups.Add(PermGroup.OperatorGroup));

        await member.SendAsync(new GuildDepositMoney { Money = 5000 }, ct);

        await HearsAsync(member, Texts.Guild.MoneyDeposited, ct, 5000u);
        await leader.WaitForAsync<GuildInfo>(x => x.Gold == 5000, HeadlessClient.DefaultTimeout, ct);
        server.Player("Cofre2").GetPoint(EPoint.GOLD).Should().Be(Yang - 5000);
        (await RowsAsync(server, guild, memberId)).Should().Be((5000u, Yang - 5000));

        // the member cannot take it back
        await member.SendAsync(new GuildWithdrawMoney { Money = 1 }, ct);
        await HearsAsync(member, Texts.Guild.MoneyNotOwner, ct);
        // nor can the owner take more than there is
        await leader.SendAsync(new GuildWithdrawMoney { Money = 5001 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyNotEnough, ct);

        await leader.SendAsync(new GuildWithdrawMoney { Money = 2000 }, ct);

        await HearsAsync(leader, Texts.Guild.MoneyWithdrawn, ct, 2000u);
        await HearsAsync(leader, Texts.Guild.MoneyWarning, ct, "Cofre1", 2000L, guild);
        server.Player("Cofre1").GetPoint(EPoint.GOLD).Should().Be(Yang + 2000);
        (await RowsAsync(server, guild, leaderId)).Should().Be((3000u, Yang + 2000));

        await server.RestartAsync();

        (await RowsAsync(server, guild, leaderId)).Should().Be((3000u, Yang + 2000));
        await using var back = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "cofre1", TestServer.Password, cancellationToken: ct);
        await back.CreateOrSelectCharacterAsync("Cofre1", Pallasite.API.Game.Types.Players.EPlayerClassGendered.SURA_MALE, ct);
        await back.EnterGameAsync(ct);
        await back.WaitForAsync<GuildInfo>(x => x.Gold == 3000, HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task ADepositAboveTheMost_AndAWithdrawalAboveWhatTheOwnerHolds_AreRefusedWholeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer(most: 6000);
        await server.InitializeAsync();
        var (leader, id) = await EnterAsync(server, "Cheio1", ct);
        await using var _ = leader;
        var guild = await FoundAsync(server, "Cheio", "Cheio1", ct);

        await leader.SendAsync(new GuildDepositMoney { Money = Yang + 1 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyNotEnoughYang, ct);
        await leader.SendAsync(new GuildDepositMoney { Money = 6001 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyFull, ct);
        await leader.SendAsync(new GuildDepositMoney { Money = 6000 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyDeposited, ct, 6000u);

        await server.OnTheTickAsync(() => server.Player("Cheio1").SetPoint(EPoint.GOLD, (uint)YangLimit.Max - 100));
        await leader.SendAsync(new GuildWithdrawMoney { Money = 100 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyTooRich, ct);
        server.Player("Cheio1").GetPoint(EPoint.GOLD).Should().Be((uint)YangLimit.Max - 100);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        (await RowsAsync(server, guild, id)).Should().Be((6000u, (uint)(uint)YangLimit.Max - 100));
    }

    // held at the database: the member is put out meanwhile, and the yang comes back
    [Fact]
    public async Task ADepositOfAMemberWhoLeftMeanwhile_IsRefusedAndTheYangComesBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var writes = new Writes();
        await using var server = NewServer(writes);
        await server.InitializeAsync();
        var (leader, _) = await EnterAsync(server, "Sai1", ct);
        var (member, id) = await EnterAsync(server, "Sai2", ct);
        await using var __ = leader;
        await using var ___ = member;
        var guild = await FoundAsync(server, "Saida", "Sai1", ct, "Sai2");
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        writes.Arm = 1;
        await member.SendAsync(new GuildDepositMoney { Money = 5000 }, ct);
        await writes.Held.Task.WaitAsync(TestServer.ConditionTimeout, ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMembers.Where(x => x.PlayerId == id).ExecuteDeleteAsync(ct);
        }

        writes.Release.SetResult();

        await TestServer.WaitUntilAsync(() => Task.FromResult(server.Player("Sai2").GetPoint(EPoint.GOLD) == Yang), "the yang came back", ct);
        var connection = (Connection)server.Player("Sai2").Connection;
        await member.DisposeAsync();
        await connection.Closing.WaitAsync(TestServer.ConditionTimeout, ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        (await RowsAsync(server, guild, id)).Should().Be((0u, Yang));
    }

    [Fact]
    public async Task AGuildWithMoney_IsNotDisbandedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (leader, id) = await EnterAsync(server, "Fecha1", ct);
        await using var _ = leader;
        var guild = await FoundAsync(server, "Fecho", "Fecha1", ct);
        var player = (PlayerEntity)server.Player("Fecha1");
        await leader.SendAsync(new GuildDepositMoney { Money = 5000 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyDeposited, ct, 5000u);

        await server.OnTheTickAsync(() => GuildFounding.DisbandAsync(player, ct));

        await HearsAsync(leader, Texts.Guild.DisbandHasMoney, ct);
        (await RowsAsync(server, guild, id)).Guild.Should().Be(5000);

        await leader.SendAsync(new GuildWithdrawMoney { Money = 5000 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyWithdrawn, ct, 5000u);
        await server.OnTheTickAsync(() => GuildFounding.DisbandAsync(player, ct));

        await HearsAsync(leader, Texts.Guild.Disbanded, ct, "Fecho");
    }

    [Theory]
    [InlineData(0u, false)]
    [InlineData(1u, true)]
    [InlineData(2_147_483_647u, true)]
    [InlineData(2_147_483_648u, false)]
    public async Task TheMostAGuildKeeps_IsCheckedAtTheStartAsync(uint most, bool starts)
    {
        await using var server = NewServer(most: most);

        var start = async () => await server.InitializeAsync();

        if (starts) await start.Should().NotThrowAsync();
        else (await start.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain("Game:Guild:MaxMoney");
    }

    // the staff are told by the sum of the day, once; with 0, never
    [Theory]
    [InlineData(3000u, 1)]
    [InlineData(0u, 0)]
    public async Task TheStaffAreTold_WhenTheWithdrawalsOfTheDayPassTheLimit_OnceAsync(uint limit, int warnings)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer(warning: limit);
        await server.InitializeAsync();
        var (leader, _) = await EnterAsync(server, "Soma1", ct);
        await using var __ = leader;
        var guild = await FoundAsync(server, "Somas", "Soma1", ct);
        await server.OnTheTickAsync(() => server.Player("Soma1").Groups.Add(PermGroup.OperatorGroup));
        await leader.SendAsync(new GuildDepositMoney { Money = 6000 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyDeposited, ct, 6000u);

        foreach (var amount in new[] { 2000u, 1500u, 500u })
        {
            await leader.SendAsync(new GuildWithdrawMoney { Money = amount }, ct);
            await HearsAsync(leader, Texts.Guild.MoneyWithdrawn, ct, amount);
        }

        await leader.SyncAsync(ct);
        server.Logs.Count(x => x.Contains("yang taken from guild", StringComparison.Ordinal)).Should().Be(warnings);
        if (warnings > 0) server.Logs.Should().Contain(x => x.Contains($"3500 yang taken from guild {guild}", StringComparison.Ordinal));
    }

    // the staff's removal takes the money out of the game
    [Fact]
    public async Task AGuildRemovedByTheStaff_HasItsMoneyCountedAsGoneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (leader, id) = await EnterAsync(server, "Fim1", ct);
        await using var _ = leader;
        var guild = await FoundAsync(server, "Fim", "Fim1", ct);
        await leader.SendAsync(new GuildDepositMoney { Money = 5432 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyDeposited, ct, 5432u);
        var before = EconomyMeter.Total(yang: true, created: false, MoveReason.GuildRemoved);

        using var scope = server.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IGuildManager>().RemoveGuildAsync(guild, ct);

        var moves = await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMoneyMoves.AsNoTracking()
            .Where(x => x.GuildId == guild && x.Amount < 0).Select(x => x.Amount).ToListAsync(ct);
        moves.Should().Equal(-5432L);
        (EconomyMeter.Total(yang: true, created: false, MoveReason.GuildRemoved) - before).Should().BeGreaterThanOrEqualTo(5432);
    }

    // while a withdrawal is being written its room in the bag is kept: a pile that would take it stays on the ground
    [Fact]
    public async Task YangPickedUpWhileAWithdrawalIsWritten_LeavesRoomForItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var writes = new Writes();
        await using var server = NewServer(writes);
        await server.InitializeAsync();
        var (leader, id) = await EnterAsync(server, "Lugar1", ct);
        await using var _ = leader;
        var guild = await FoundAsync(server, "Lugar", "Lugar1", ct);
        await leader.SendAsync(new GuildDepositMoney { Money = 5000 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyDeposited, ct, 5000u);
        var player = server.Player("Lugar1");
        await server.OnTheTickAsync(() => player.Map!.AddGroundItem(new ItemInstance { ItemId = 1 }, player.PositionX, player.PositionY, 1000));
        var pile = await leader.WaitForAsync<GroundItemAdd>(g => g.ItemId == 1, HeadlessClient.DefaultTimeout, ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, (uint)YangLimit.Max - 1500));
        writes.ArmUnit = 1; // SetPoint queued a save of its own: it must not be the write that is held
        await leader.SendAsync(new GuildWithdrawMoney { Money = 1000 }, ct);
        await writes.Held.Task.WaitAsync(TestServer.ConditionTimeout, ct);
        try
        {
            // a pile that was taken would wait for its own write, behind the held one
            await server.OnTheTickAsync(() => player.PickupAsync((IGroundItem)player.Map!.GetEntity(pile.Vid)!))
                .WaitAsync(TestServer.ConditionTimeout, ct);
            player.GetPoint(EPoint.GOLD).Should().Be((uint)YangLimit.Max - 1500, "the pile stays");
        }
        finally
        {
            writes.Release.SetResult();
        }

        await HearsAsync(leader, Texts.Guild.MoneyWithdrawn, ct, 1000u);
        player.GetPoint(EPoint.GOLD).Should().Be((uint)YangLimit.Max - 500);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        (await RowsAsync(server, guild, id)).Should().Be((4000u, (uint)YangLimit.Max - 500));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChangeWhoseCommitLandedAndWasNotAnswered_CountsOnceAsync(bool withdraw)
    {
        var ct = TestContext.Current.CancellationToken;
        var writes = new Writes();
        await using var server = NewServer(writes);
        await server.InitializeAsync();
        var (leader, id) = await EnterAsync(server, "Perde1", ct);
        await using var _ = leader;
        var guild = await FoundAsync(server, "Perdida", "Perde1", ct);
        await leader.SendAsync(new GuildDepositMoney { Money = 5000 }, ct);
        await HearsAsync(leader, Texts.Guild.MoneyDeposited, ct, 5000u);
        var queue = server.Services.GetRequiredService<WriteBehindQueue>();
        await queue.FlushAsync();
        writes.AfterCommit = () => throw new TimeoutException("the connection was lost");

        if (withdraw) await leader.SendAsync(new GuildWithdrawMoney { Money = 1000 }, ct);
        else await leader.SendAsync(new GuildDepositMoney { Money = 1000 }, ct);

        await HearsAsync(leader, withdraw ? Texts.Guild.MoneyWithdrawn : Texts.Guild.MoneyDeposited, ct, 1000u);
        await queue.FlushAsync();
        (await RowsAsync(server, guild, id)).Should().Be(withdraw ? (4000u, Yang - 4000) : (6000u, Yang - 6000));
    }
}
