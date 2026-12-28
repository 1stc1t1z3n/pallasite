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
/// A donation of experience to the guild: the player's experience is in the database before the guild takes it
/// (so a crash never leaves both), and the guild is charged only what fits up to its last level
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

    /// <summary>The guild's side of a donation as the test wants it: it fails, or takes less than it was given</summary>
    private sealed class Guilds(Pallasite.Game.Persistence.GameDbContext db, IGuildExperienceManager table,
        TimeProvider time, IOptions<GameOptions> options, Func<uint, Task<uint>>? donate)
        : GuildManager(db, table, time, options)
    {
        public override Task<uint> AddExperienceAsync(uint spenderId, uint guildId, uint amount,
            CancellationToken token = default) =>
            donate is null ? base.AddExperienceAsync(spenderId, guildId, amount, token) : donate(amount);
    }

    private static TestServer NewServer(Func<uint, Task<uint>>? donate = null) => new()
    {
        ReplaceServices = services =>
        {
            services.RemoveAll<IGuildExperienceManager>();
            services.AddSingleton<IGuildExperienceManager, SmallTable>();
            if (donate is null) return;
            services.RemoveAll<IGuildManager>();
            services.AddScoped<IGuildManager>(sp => ActivatorUtilities.CreateInstance<Guilds>(sp, donate));
        }
    };

    /// <summary>A server where the guild's side of each donation waits for <paramref name="release"/>, and is counted</summary>
    private static TestServer HeldServer(TaskCompletionSource release, System.Collections.Concurrent.ConcurrentQueue<string> held) => new()
    {
        GameSettings = o => o.Guild.DonationCommandSeconds = 0,
        ReplaceServices = services =>
        {
            services.RemoveAll<IGuildExperienceManager>();
            services.AddSingleton<IGuildExperienceManager, SmallTable>();
            CloseSaveTests.Decorate<IGuildManager>(services, method =>
            {
                if (method != nameof(IGuildManager.AddExperienceAsync)) return Task.CompletedTask;
                held.Enqueue(method);
#pragma warning disable VSTHRD003 // the test completes it
                return release.Task;
#pragma warning restore VSTHRD003
            });
        }
    };

    /// <summary>The guild's experience, what the donor spent on it, and the donor's experience, as the database has them</summary>
    private static async Task<(uint Guild, uint Spent, uint Player)> RowsAsync(TestServer server, uint guild, uint player)
    {
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return (await db.Guilds.AsNoTracking().Where(x => x.Id == guild).Select(x => x.Experience).SingleAsync(),
            await db.GuildMembers.AsNoTracking().Where(x => x.PlayerId == player).Select(x => x.SpentExperience).SingleAsync(),
            await db.Players.AsNoTracking().Where(x => x.Id == player).Select(x => x.Experience).SingleAsync());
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
    public async Task Donation_HeldWhileTheCharacterLogsInAgain_IsTakenAndCreditedOnceAsync(Again how)
    {
        var ct = TestContext.Current.CancellationToken;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var server = HeldServer(release, held);
        await server.InitializeAsync();
        var (first, character) = await server.EnterGameAsync("doa6", "Doador6", ct);
        await using var _ = first;
        var (guild, _, _) = await GuildOfAsync(server, "Doador6", "Volta", 1, 0, 250, ct);
        var old = (Connection)server.Player("Doador6").Connection;
        var accountId = server.Player("Doador6").Player.AccountId;

        await first.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(!held.IsEmpty), "the guild's side is held", ct);

        if (how == Again.AfterADrop) await first.DisposeAsync();
        if (how == Again.KeyLost)
        {
            await server.Services.GetRequiredService<ICacheManager>().Shared.DelAsync($"account:token:{accountId}");
        }

        var login = HeadlessClient.ConnectAsync(server.Auth, server.Game, "doa6", TestServer.Password, cancellationToken: ct);
        await Task.Delay(1500, ct);
        release.SetResult();

        await using var second = await login;
        await old.Closing.WaitAsync(TestServer.ConditionTimeout, ct);
        await second.CreateOrSelectCharacterAsync("Doador6", EPlayerClassGendered.SURA_MALE, ct);
        await second.EnterGameAsync(ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Doador6") is not null), "back in the world", ct);
        var current = server.Player("Doador6");
        current.Player.Experience.Should().Be(50, "the new session reads the charge, and nothing came back");
        var connection = (Connection)current.Connection;
        await second.DisposeAsync();
        await connection.Closing.WaitAsync(TestServer.ConditionTimeout, ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();

        (await RowsAsync(server, guild, character.Id)).Should().Be((200u, 200u, 50u));
        held.Should().ContainSingle();
    }

    [Fact]
    public async Task Donation_ASecondOneWhileTheFirstIsHeld_WaitsForItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var server = HeldServer(release, held);
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("doa7", "Doador7", ct);
        await using var _ = bot;
        var (guild, _, _) = await GuildOfAsync(server, "Doador7", "Espera", 1, 0, 250, ct);

        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 100 }, ct);
        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 100 }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(!held.IsEmpty), "the first is held", ct);
        await Task.Delay(1500, ct);

        held.Should().ContainSingle("the second is not started while the first is held");
        server.Player("Doador7").Player.Experience.Should().Be(150, "only the first is charged");
        release.SetResult();

        await TestServer.WaitUntilAsync(async () => await RowsAsync(server, guild, character.Id) == (200u, 200u, 50u),
            "both were taken, one after the other", ct);
    }

    /// <summary>A donation of 200 of 250 to a guild whose side is <paramref name="donate"/>, until <paramref name="done"/></summary>
    private static async Task<(uint Memory, uint Stored)> DonateAsync(Func<uint, Task<uint>> donate,
        Func<uint, uint, string, bool> done, CancellationToken ct)
    {
        await using var server = NewServer(donate);
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("doa3", "Doador3", ct);
        await using var _ = bot;
        var (_, _, stored) = await GuildOfAsync(server, "Doador3", "Falhas", 1, 0, 250, ct);
        var player = server.Player("Doador3");

        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);

        await TestServer.WaitUntilAsync(async () => done(player.Player.Experience, await stored(),
            string.Join('\n', server.Logs)), "the donation ended", ct);
        return (player.Player.Experience, await stored());
    }

    // the server's own table, read from the data folder at start: with it a guild goes up a level
    [Fact]
    public async Task Donation_WithTheTableOfTheDataFolder_TheGuildGoesUpALevelAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            DataFiles = new Dictionary<string, string> { ["exp_guild.csv"] = "200\n500\n" }
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("doa9", "Doador9", ct);
        await using var _ = bot;
        var (_, row, _) = await GuildOfAsync(server, "Doador9", "Sobe", 1, 0, 250, ct);

        await bot.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);

        await TestServer.WaitUntilAsync(async () => (await row()).Level == 2, "the guild is at level 2", ct);
    }

    [Fact]
    public async Task Donation_WhenTheGuildFailsBeforeItsCommit_TheExperienceIsGivenBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (memory, stored) = await DonateAsync(_ => throw new TimeoutException("deadlock"),
            (m, s, _) => m == 250 && s == 250, ct);
        (memory, stored).Should().Be((250u, 250u));
    }

    [Fact]
    public async Task Donation_WhenTheCommitOfTheGuildIsNotKnown_TheExperienceIsNotGivenBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (memory, stored) = await DonateAsync(
            _ => throw new WriteOutcomeUnknownException("the connection was lost"),
            (_, _, logs) => logs.Contains("may or may not have been written"), ct);
        (memory, stored).Should().Be((50u, 50u));
    }

    [Fact]
    public async Task Donation_WhenTheGuildTakesLess_OnlyTheDifferenceIsGivenBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (memory, stored) = await DonateAsync(_ => Task.FromResult(100u), (m, s, _) => m == 150 && s == 150, ct);
        (memory, stored).Should().Be((150u, 150u));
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
