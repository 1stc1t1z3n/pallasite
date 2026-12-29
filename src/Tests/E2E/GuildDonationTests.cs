using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Game.Types.Players;
using Pallasite.Core.Networking;
using Pallasite.Game.Persistence;
using Microsoft.Extensions.Options;
using Xunit;

namespace E2E;

/// <summary>
/// A donation of experience to the guild: the player's charge and the guild's credit are written together, and the guild
/// takes only what fits up to its last level
/// </summary>
public sealed class GuildDonationTests
{
    /// <summary>Level 1 needs 300, level 2 needs 500, level 3 is the last</summary>
    private sealed class SmallTable : IGuildExperienceManager, ILoadable
    {
        public byte MaxLevel => 3;
        public uint GetNeededExperience(byte level) => level switch { 1 => 300u, 2 => 500u, _ => 0u };
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
    }

    private static TestServer NewServer() => new()
    {
        ReplaceServices = services =>
        {
            services.RemoveAll<IGuildExperienceManager>();
            services.AddSingleton<IGuildExperienceManager, SmallTable>();
        }
    };

    /// <summary>Holds the next transaction that starts once armed, or fails after the next commit</summary>
    private sealed class Writes : DbTransactionInterceptor
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Arm;
        public Func<Task>? AfterCommit;

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref Arm, 0) == 1)
            {
                Held.SetResult();
#pragma warning disable VSTHRD003 // the test completes it
                await Release.Task;
#pragma warning restore VSTHRD003
            }

            return result;
        }

        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref AfterCommit, null) is { } after) await after();
        }
    }

    private static TestServer WritesServer(Writes writes) => new()
    {
        GameSettings = o => o.Guild.DonationCommandSeconds = 0,
        ReplaceServices = services =>
        {
            services.RemoveAll<IGuildExperienceManager>();
            services.AddSingleton<IGuildExperienceManager, SmallTable>();
            services.AddSingleton<IInterceptor>(writes);
        }
    };

    /// <summary>The guild's experience, what the donor spent on it, and the donor's experience, as the database has them</summary>
    private static async Task<(uint Guild, uint Spent, uint Player)> RowsAsync(TestServer server, uint guild, uint player)
    {
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return (await db.Guilds.AsNoTracking().Where(x => x.Id == guild).Select(x => x.Experience).SingleAsync(),
            await db.GuildMembers.AsNoTracking().Where(x => x.PlayerId == player).Select(x => x.SpentExperience).SingleOrDefaultAsync(),
            await db.Players.AsNoTracking().Where(x => x.Id == player).Select(x => x.Experience).SingleAsync());
    }

    [Fact]
    public async Task ADonation_TellsTheMembersHereTheDonorsShareAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (donor, _) = await server.EnterGameAsync("doa8", "Doador8", ct);
        await using var _a = donor;
        var (other, _) = await server.EnterGameAsync("doa9", "Doador9", ct);
        await using var _b = other;
        var (guild, _, _) = await GuildOfAsync(server, "Doador8", "Parte", 1, 0, 250, ct);
        var vid = server.Player("Doador8").Player.Id;
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().AddMemberAsync(guild, server.Player("Doador9").Player.Id, 3, ct);
        }

        await server.OnTheTickAsync(() => server.Player("Doador9").RefreshGuildAsync());
        await other.SyncAsync(ct);
        var mark = other.PacketLog.Count;
        await donor.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);

        await other.WaitForAsync<GuildMemberPacket>(p => p.Members is [var m] && m.PlayerId == vid && m.SpentExperience == 200,
            HeadlessClient.DefaultTimeout, ct);
        await other.SyncAsync(ct);
        other.PacketLog.Skip(mark).Where(e => !e.Sent).Select(e => e.Packet).OfType<GuildMemberPacket>().Should().ContainSingle();

        // a level after it tells both
        await server.OnTheTickAsync(() => server.Player("Doador8").SetPoint(EPoint.LEVEL, 2));
        await other.WaitForAsync<GuildMemberPacket>(p => p.Members is [var m] && m.PlayerId == vid && m.Level == 2, HeadlessClient.DefaultTimeout, ct);
        await other.SyncAsync(ct);
        var last = other.PacketLog.Where(e => !e.Sent).Select(e => e.Packet).OfType<GuildMemberPacket>().Last().Members.Single();
        (last.Level, last.SpentExperience).Should().Be(((byte)2, 200u));
    }

    public enum Again
    {
        /// <summary>The client drops and logs in again</summary>
        AfterADrop,

        /// <summary>A second login while the first is connected takes the session over</summary>
        TakingOver,

        /// <summary>The session's key is gone, so the second login is let in and the game closes the first</summary>
        KeyLost,
    }

    [Theory]
    [InlineData(Again.AfterADrop)]
    [InlineData(Again.TakingOver)]
    [InlineData(Again.KeyLost)]
    public Task Donation_HeldWhileTheCharacterLogsInAgain_IsTakenAndCreditedOnceAsync(Again how) =>
        HeldOverARelogAsync(how, refused: false);

    // the donor is no longer a member when the write comes: nothing is taken, though the character is back in another session
    [Theory]
    [InlineData(Again.AfterADrop)]
    [InlineData(Again.TakingOver)]
    [InlineData(Again.KeyLost)]
    public Task Donation_RefusedAfterTheCharacterLoggedInAgain_TakesNothingAsync(Again how) =>
        HeldOverARelogAsync(how, refused: true);

    private static async Task HeldOverARelogAsync(Again how, bool refused)
    {
        var ct = TestContext.Current.CancellationToken;
        var writes = new Writes();
        await using var server = WritesServer(writes);
        await server.InitializeAsync();
        var (first, character) = await server.EnterGameAsync("doa6", "Doador6", ct);
        await using var _ = first;
        var (guild, _, _) = await GuildOfAsync(server, "Doador6", "Volta", 1, 0, 250, ct);
        var old = (Connection)server.Player("Doador6").Connection;
        var accountId = server.Player("Doador6").Player.AccountId;

        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        writes.Arm = 1;
        await first.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);
        await writes.Held.Task.WaitAsync(TestServer.ConditionTimeout, ct);

        if (how == Again.AfterADrop) await first.DisposeAsync();
        if (how == Again.KeyLost)
        {
            await server.Services.GetRequiredService<ICacheManager>().Shared.DelAsync($"account:token:{accountId}");
        }

        var login = HeadlessClient.ConnectAsync(server.Auth, server.Game, "doa6", TestServer.Password, cancellationToken: ct);
        await Task.Delay(1500, ct);
        if (refused)
        {
            using var scope = server.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMembers.Where(x => x.PlayerId == character.Id)
                .ExecuteDeleteAsync(ct);
        }

        writes.Release.SetResult();

        await using var second = await login;
        await old.Closing.WaitAsync(TestServer.ConditionTimeout, ct);
        await second.CreateOrSelectCharacterAsync("Doador6", EPlayerClassGendered.SURA_MALE, ct);
        await second.EnterGameAsync(ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Doador6") is not null), "back in the world", ct);
        var current = server.Player("Doador6");
        current.Player.Experience.Should().Be(refused ? 250u : 50u, "the new session reads what the one write left");
        var connection = (Connection)current.Connection;
        await second.DisposeAsync();
        await connection.Closing.WaitAsync(TestServer.ConditionTimeout, ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();

        (await RowsAsync(server, guild, character.Id)).Should().Be(refused ? (0u, 0u, 250u) : (200u, 200u, 50u));
    }

    [Fact]
    public async Task Donation_ASecondOneWhileTheFirstIsHeld_WaitsForItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var writes = new Writes();
        await using var server = WritesServer(writes);
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("doa7", "Doador7", ct);
        await using var _ = bot;
        var (guild, _, _) = await GuildOfAsync(server, "Doador7", "Espera", 1, 0, 250, ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        writes.Arm = 1;

        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 100 }, ct);
        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 100 }, ct);
        await writes.Held.Task.WaitAsync(TestServer.ConditionTimeout, ct);
        await Task.Delay(1500, ct);

        server.Player("Doador7").Player.Experience.Should().Be(150, "the second is not started while the first is held");
        writes.Release.SetResult();

        await TestServer.WaitUntilAsync(async () => await RowsAsync(server, guild, character.Id) == (200u, 200u, 50u),
            "both were taken, one after the other", ct);
    }

    private static async Task<(uint GuildId, Func<Task<(byte Level, uint Experience)>> Guild, Func<Task<uint>> Stored)>
        GuildOfAsync(TestServer server, string name, string guildName, byte level, uint guildExperience,
            uint experience, CancellationToken ct)
    {
        var player = server.Player(name);
        GuildData guild;
        using (var scope = server.Services.CreateScope())
        {
            guild = await scope.ServiceProvider.GetRequiredService<IGuildManager>()
                .CreateGuildAsync(guildName, player.Player.Id, ct);
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == guild.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Level, level)
                    .SetProperty(g => g.Experience, guildExperience), ct);
        }

        await server.OnTheTickAsync(async () =>
        {
            await player.RefreshGuildAsync();
            player.SetPoint(EPoint.EXPERIENCE, experience);
        });

        async Task<(byte, uint)> GuildRowAsync()
        {
            using var scope = server.Services.CreateScope();
            var row = await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.AsNoTracking()
                .SingleAsync(x => x.Id == guild.Id, ct);
            return (row.Level, row.Experience);
        }

        async Task<uint> StoredAsync()
        {
            using var scope = server.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking()
                .Where(x => x.Id == player.Player.Id).Select(x => x.Experience).SingleAsync(ct);
        }

        return (guild.Id, GuildRowAsync, StoredAsync);
    }

    // the guild filled up between the read and the write
    [Fact]
    public async Task Donation_TheGuildCannotTakeItAnyMore_IsRefusedAndSaidAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var writes = new Writes();
        await using var server = WritesServer(writes);
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("doa10", "Doador10", ct);
        await using var _ = bot;
        var (guild, _, _) = await GuildOfAsync(server, "Doador10", "Enche", 1, 0, 250, ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        writes.Arm = 1;
        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);
        await writes.Held.Task.WaitAsync(TestServer.ConditionTimeout, ct);
        using (var scope = server.Services.CreateScope())
        {
            // the last level, 100 short of the next one there is not: 200 no longer fit
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == guild)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Level, (byte)2).SetProperty(g => g.Experience, 400u), ct);
        }

        writes.Release.SetResult();

        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Guild.DonationRefused.Format(Language.Pt),
            HeadlessClient.DefaultTimeout, ct);
        server.Player("Doador10").Player.Experience.Should().Be(250);
        var connection = (Connection)server.Player("Doador10").Connection;
        await bot.DisposeAsync(); // the logout saves what he has
        await connection.Closing.WaitAsync(TestServer.ConditionTimeout, ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        (await RowsAsync(server, guild, character.Id)).Should().Be((400u, 0u, 250u));
    }

    // a level gained while the donation is on its way: what is given back is experience, and he ends as if he had never donated
    [Fact]
    public async Task Donation_RefusedAfterALevelGained_EndsAsWithoutItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var writes = new Writes();
        await using var server = WritesServer(writes);
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("doa12", "Doador12", ct);
        await using var _ = bot;
        var (guild, _, _) = await GuildOfAsync(server, "Doador12", "Nivel", 1, 0, 250, ct);
        var player = server.Player("Doador12");
        var (level, needed) = (player.Player.Level, player.GetPoint(EPoint.NEEDED_EXPERIENCE));
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        writes.Arm = 1;
        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);
        await writes.Held.Task.WaitAsync(TestServer.ConditionTimeout, ct);
        await server.OnTheTickAsync(() => player.AddPoint(EPoint.EXPERIENCE, (int)needed - 40)); // 50 left: the level, and 10 over
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == guild)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Level, (byte)2).SetProperty(g => g.Experience, 400u), ct);
        }

        writes.Release.SetResult();
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Guild.DonationRefused.Format(Language.Pt),
            HeadlessClient.DefaultTimeout, ct);

        (player.Player.Level, player.Player.Experience).Should().Be(((byte)(level + 1), 210u)); // 250 + needed - 40, less needed
    }

    private sealed class Unheard : IGuildSync
    {
        public Task AnnounceRemovedAsync(uint guildId) => Task.CompletedTask;

        public Task AnnounceChangedAsync(uint guildId, uint playerId) =>
            playerId == 0 ? Task.FromException(new TimeoutException("the shared cache did not answer")) : Task.CompletedTask;
    }

    [Fact]
    public async Task Donation_ThatCannotBeAnnounced_StandsAndIsLoggedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            ReplaceServices = services =>
            {
                services.RemoveAll<IGuildExperienceManager>();
                services.AddSingleton<IGuildExperienceManager, SmallTable>();
                services.AddSingleton<IGuildSync, Unheard>();
            }
        };
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("doa13", "Doador13", ct);
        await using var _ = bot;
        var (guild, _, _) = await GuildOfAsync(server, "Doador13", "Muda", 1, 0, 250, ct);

        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(server.Logs.Any(x => x.Contains("could not be told", StringComparison.Ordinal))),
            "the failure was logged", ct);
        (await RowsAsync(server, guild, character.Id)).Should().Be((200u, 200u, 50u));
        server.Player("Doador13").Player.Experience.Should().Be(50);
    }

    // the commit landed and the connection was lost: the write is tried again and counts once; with the session gone by then,
    // the outcome is not known and nothing of the player is written over it
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Donation_WhoseCommitLandedAndWasNotAnswered_CountsOnceAsync(bool sessionGone)
    {
        var ct = TestContext.Current.CancellationToken;
        var writes = new Writes();
        await using var server = WritesServer(writes);
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("doa11", "Doador11", ct);
        await using var _ = bot;
        var (guild, _, _) = await GuildOfAsync(server, "Doador11", "Perdida", 1, 0, 250, ct);
        var queue = server.Services.GetRequiredService<WriteBehindQueue>();
        await queue.FlushAsync();
        writes.AfterCommit = async () =>
        {
            if (sessionGone)
            {
                using var scope = server.Services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(x => x.Id == character.Id)
                    .ExecuteUpdateAsync(x => x.SetProperty(p => p.SessionNumber, p => p.SessionNumber + 1), CancellationToken.None);
            }

            throw new TimeoutException("the connection was lost");
        };

        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);

        await TestServer.WaitUntilAsync(async () => sessionGone
            ? server.World.GetPlayer("Doador11") is null
            : (await RowsAsync(server, guild, character.Id)).Guild == 200 && server.Player("Doador11").Player.Experience == 50,
            "the donation ended", ct);
        await queue.FlushAsync();
        (await RowsAsync(server, guild, character.Id)).Should().Be((200u, 200u, 50u));
    }

    [Fact]
    public async Task Donation_TooSoonAfterAnother_IsRefusedAndChargesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            GameSettings = o => o.Guild.DonationCommandSeconds = 600,
            ReplaceServices = services =>
            {
                services.RemoveAll<IGuildExperienceManager>();
                services.AddSingleton<IGuildExperienceManager, SmallTable>();
            }
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("doa4", "Doador4", ct);
        await using var _ = bot;
        var (_, guild, _) = await GuildOfAsync(server, "Doador4", "Depressa", 1, 0, 250, ct);

        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 100 }, ct);
        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 100 }, ct);

        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Guild.TooFast.Format(Language.Pt),
            HeadlessClient.DefaultTimeout, ct);
        (await guild()).Experience.Should().Be(100);
        server.Player("Doador4").Player.Experience.Should().Be(150);
    }

    [Fact]
    public async Task Donation_ThatGoesUpTwoLevels_GivesBothPointsAndFillsTheSpiritAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            DataFiles = new Dictionary<string, string> { ["exp_guild.csv"] = "100\n100\n500\n" }
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("doa5", "Doador5", ct);
        await using var _ = bot;
        var (id, guild, _) = await GuildOfAsync(server, "Doador5", "Salto", 1, 0, 250, ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == id)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Spirit, 5), ct);
        }

        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);

        var skills = await bot.WaitForAsync<GuildSkillList>(p => p.Points == 2, HeadlessClient.DefaultTimeout, ct);
        skills.Spirit.Should().Be(skills.SpiritMax).And.Be(GuildSkills.Wire(GuildSkills.MaxSpirit(3)));
        (await guild()).Should().Be(((byte)3, 0u));
    }

    [Fact]
    public async Task Donation_WhenTheGuildHasIt_TheExperienceOfThePlayerIsInTheDatabaseAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("doa", "Doador", ct);
        await using var _ = bot;
        var (_, guild, stored) = await GuildOfAsync(server, "Doador", "Doacoes", 1, 0, 250, ct);

        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);

        await TestServer.WaitUntilAsync(async () => (await guild()).Experience == 200, "the guild took 200", ct);
        (await stored()).Should().Be(50, "the player's experience was committed before the guild took it");
        server.Player("Doador").Player.Experience.Should().Be(50);
    }

    [Fact]
    public async Task Donation_AboveWhatFitsInTheLastLevel_ChargesOnlyWhatFitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("doa2", "Doador2", ct);
        await using var _ = bot;
        // level 2 needs 500, it has 400: 100 take it to the last level
        var (_, guild, stored) = await GuildOfAsync(server, "Doador2", "Cheia", 2, 400, 250, ct);

        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);

        await TestServer.WaitUntilAsync(async () => (await guild()).Level == 3, "the guild is at the last level", ct);
        (await guild()).Should().Be(((byte)3, 0u));
        server.Player("Doador2").Player.Experience.Should().Be(150);
        (await stored()).Should().Be(150);
    }
}
