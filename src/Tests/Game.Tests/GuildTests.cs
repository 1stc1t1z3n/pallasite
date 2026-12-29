using AwesomeAssertions;
using Game.Tests.Extensions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Pallasite.Game.Persistence;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Game.Types;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.Persistence.Extensions;
using Pallasite.Tests;

namespace Game.Tests;

public class GuildTests(TestDatabases databases)
{
    [Fact]
    public async Task AddExperience_CleanAsync()
    {
        var gm = await SetupGuildAsync();
        await gm.AddExperienceAsync(1, 1, 600_000, TestContext.Current.CancellationToken);
        var guild = await gm.GetGuildForPlayerAsync(1, TestContext.Current.CancellationToken);
        guild.Should().BeEquivalentTo(new GuildData
        {
            Level = 2,
            Experience = 0,
            MaxMemberCount = 34,
            Members =
            [
                new GuildMemberData
                {
                    Id = 1,
                    Name = "Admin",
                    Level = 99,
                    Class = 0,
                    IsLeader = true,
                    Rank = 1,
                    SpentExperience = 600_000
                }
            ]
        }, cfg => cfg
            .Including(x => x.Level)
            .Including(x => x.Experience)
            .Including(x => x.MaxMemberCount)
            .Including(x => x.Members));
    }

    [Fact]
    public async Task AddExperience_ExistingAsync()
    {
        var gm = await SetupGuildAsync();
        await gm.AddExperienceAsync(1, 1, 300_000, TestContext.Current.CancellationToken);
        await gm.AddExperienceAsync(1, 1, 600_000, TestContext.Current.CancellationToken);
        var guild = await gm.GetGuildForPlayerAsync(1, TestContext.Current.CancellationToken);
        guild.Should().BeEquivalentTo(new GuildData
        {
            Level = 2,
            Experience = 300_000,
            MaxMemberCount = 34,
            Members =
            [
                new GuildMemberData
                {
                    Id = 1,
                    Name = "Admin",
                    Level = 99,
                    Class = 0,
                    IsLeader = true,
                    Rank = 1,
                    SpentExperience = 900_000
                }
            ]
        }, cfg => cfg
            .Including(x => x.Level)
            .Including(x => x.Experience)
            .Including(x => x.MaxMemberCount)
            .Including(x => x.Members));
    }

    [Fact]
    public async Task AddExperience_Existing_AddPerfectAsync()
    {
        var gm = await SetupGuildAsync();
        await gm.AddExperienceAsync(1, 1, 300_000, TestContext.Current.CancellationToken);
        await gm.AddExperienceAsync(1, 1, 300_000, TestContext.Current.CancellationToken);
        var guild = await gm.GetGuildForPlayerAsync(1, TestContext.Current.CancellationToken);
        guild.Should().BeEquivalentTo(new GuildData
        {
            Level = 2,
            Experience = 0,
            MaxMemberCount = 34,
            Members =
            [
                new GuildMemberData
                {
                    Id = 1,
                    Name = "Admin",
                    Level = 99,
                    Class = 0,
                    IsLeader = true,
                    Rank = 1,
                    SpentExperience = 600_000
                }
            ]
        }, cfg => cfg
            .Including(x => x.Level)
            .Including(x => x.Experience)
            .Including(x => x.MaxMemberCount)
            .Including(x => x.Members));
    }

    // Absorb: the levels of the test table are 600 000 and 1 800 000, level 3 is the last
    [Theory]
    [InlineData(1, 0, 100u, 1, 100u, 100u)]
    [InlineData(1, 500_000, 100_000u, 2, 0u, 100_000u)]
    [InlineData(1, 0, 700_000u, 2, 100_000u, 700_000u)]
    [InlineData(1, 0, 3_000_000u, 3, 0u, 2_400_000u)] // what does not fit is not taken
    [InlineData(3, 0, 1_000u, 3, 0u, 0u)] // no row for level 3: the maximum
    public void Absorb_TakesOnlyWhatFitsAsync(byte level, uint experience, uint amount, int newLevel,
        uint newExperience, uint used)
    {
        var table = Substitute.For<IGuildExperienceManager>();
        table.GetNeededExperience(1).Returns(600_000u);
        table.GetNeededExperience(2).Returns(1_800_000u);

        GuildManager.Absorb(table, level, experience, amount).Should()
            .Be(((byte)newLevel, newExperience, used));
    }

    // The donations of two members at once, each in its own scope and connection: none is lost, on every provider
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AddExperience_TwoMembersAtOnce_NoDonationIsLostAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow),
            database: (provider, await databases.CreateAsync(provider)));
        var db = services.GetRequiredService<GameDbContext>();
        var guildId = (await services.GetRequiredService<IGuildManager>().GetGuildForPlayerAsync(1, ct))!.Id;
        db.Players.Add(new Player
        {
            Id = 2, AccountId = Guid.NewGuid(), Name = "Doador2", Empire = EEmpire.SHINSOO, CreatedAt = default,
            UpdatedAt = default, PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 1, Experience = 0, Gold = 0,
            St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = 0, PositionY = 0, Health = 1, Mana = 1, Stamina = 0,
            BodyPart = 0, HairPart = 0, GivenStatusPoints = 0, AvailableStatusPoints = 0, AvailableSkillPoints = 0
        });
        db.GuildMembers.Add(new Pallasite.Game.Persistence.Entities.Guilds.GuildMember
            { PlayerId = 2, GuildId = guildId, RankPosition = GuildConstants.DEFAULT_JOIN_RANK });
        await db.SaveChangesAsync(ct);

        async Task DonateAsync(uint player)
        {
            for (var i = 0; i < 10; i++)
            {
                using var scope = services.CreateScope();
                await ActivatorUtilities.CreateInstance<GuildManager>(scope.ServiceProvider)
                    .AddExperienceAsync(player, guildId, 1_000, ct);
            }
        }

        await Task.WhenAll(Task.Run(() => DonateAsync(1), ct), Task.Run(() => DonateAsync(2), ct));

        using var check = services.CreateScope();
        var guild = (await ActivatorUtilities.CreateInstance<GuildManager>(check.ServiceProvider)
            .GetGuildByIdAsync(guildId, ct))!;
        guild.Experience.Should().Be(20_000);
        guild.Members.Select(x => x.SpentExperience).Should().Equal(10_000, 10_000);
    }

    [Fact]
    public async Task AddExperience_TheMaximumLevel_TakesWhatFitsAndNothingMoreAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var gm = await SetupGuildAsync();

        // level 1 needs 600 000, level 2 1 800 000, and level 3 is the last: 2 400 000 take it there
        (await gm.AddExperienceAsync(1, 1, 3_000_000, ct)).Should().Be(2_400_000);
        var guild = (await gm.GetGuildForPlayerAsync(1, ct))!;
        (guild.Level, guild.Experience, guild.MaxMemberCount).Should().Be((3, 0u, (ushort)36));
        guild.Members.Single().SpentExperience.Should().Be(2_400_000);

        (await gm.AddExperienceAsync(1, 1, 100, ct)).Should().Be(0);
    }

    // The commit is the one step whose result can be unknown: it failed after it landed. On every provider.
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AddExperience_WhenTheConnectionFailsAtTheCommit_TheResultIsNotKnownAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var commits = new CommitHook();
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow),
            database: (provider, await databases.CreateAsync(provider)), interceptors: commits);
        var gm = services.GetRequiredService<IGuildManager>();
        commits.After = () => throw new IOException("connection lost");

        var add = () => gm.AddExperienceAsync(1, 1, 1_000, ct);

        await add.Should().ThrowExactlyAsync<WriteOutcomeUnknownException>();
        (await gm.GetGuildByIdAsync(1, ct))!.Experience.Should().Be(1_000, "the commit did land");
    }

    // A command that fails before the commit: its own exception comes out and nothing of the donation is left
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AddExperience_WhenACommandFails_TheExceptionComesOutAndNothingChangesAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var failures = new WriteFailures();
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow),
            database: (provider, await databases.CreateAsync(provider)), interceptors: failures);
        var gm = services.GetRequiredService<IGuildManager>();
        await gm.AddExperienceAsync(1, 1, 1_000, ct);
        failures.On("UPDATE", "GuildMembers"); // after the lock and the reads, before the guild's own update

        var add = () => gm.AddExperienceAsync(1, 1, 2_000, ct);

        (await add.Should().ThrowAsync<Exception>()).Which.Should().NotBeOfType<WriteOutcomeUnknownException>();
        failures.Stop();
        var guild = (await gm.GetGuildByIdAsync(1, ct))!;
        guild.Experience.Should().Be(1_000);
        guild.Members.Single().SpentExperience.Should().Be(1_000);
    }

    [Fact]
    public async Task AddExperience_ForAPlayerWithoutGuild_TakesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var gm = await SetupGuildAsync();
        await gm.RemoveMemberAsync(1, ct);

        (await gm.AddExperienceAsync(1, 1, 100, ct)).Should().Be(0);
    }

    [Fact]
    public async Task APermission_AskedOfOneWhoIsNoMember_IsNotHisAsync()
    {
        var gm = await SetupGuildAsync();

        (await gm.HasPermissionAsync(999, GuildRankPermissions.ADD_MEMBER, TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    private static async Task<bool> MarkedAsync(IGuildManager guilds, uint playerId) =>
        (await guilds.GetGuildForPlayerAsync(playerId, TestContext.Current.CancellationToken))!.Members.Single(x => x.Id == playerId).IsLeader;

    [Fact]
    public async Task SetLeader_OtherGuild_DoesNotChangeMemberAsync()
    {
        var gm = await SetupGuildAsync();
        var guild = (await gm.GetGuildForPlayerAsync(1, TestContext.Current.CancellationToken))!;

        (await gm.SetLeaderAsync(guild.Id + 1, 1, false, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await MarkedAsync(gm, 1)).Should().BeTrue();

        (await gm.SetLeaderAsync(guild.Id, 1, false, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await MarkedAsync(gm, 1)).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteNews_OtherAuthor_IsKeptAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var gm = await SetupGuildAsync();
        var guild = (await gm.GetGuildForPlayerAsync(1, ct))!;
        var newsId = await gm.CreateNewsAsync(guild.Id, "hello", 1, ct);

        (await gm.DeleteNewsAsync(guild.Id, newsId, authorId: 2, ct)).Should().BeFalse();
        (await gm.DeleteNewsAsync(guild.Id + 1, newsId, authorId: null, ct)).Should().BeFalse();
        (await gm.GetGuildNewsAsync(guild.Id, ct)).Should().ContainSingle();

        (await gm.DeleteNewsAsync(guild.Id, newsId, authorId: 1, ct)).Should().BeTrue();
        (await gm.GetGuildNewsAsync(guild.Id, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteNews_AnyAuthor_DeletesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var gm = await SetupGuildAsync();
        var guild = (await gm.GetGuildForPlayerAsync(1, ct))!;
        var newsId = await gm.CreateNewsAsync(guild.Id, "hello", 1, ct);

        (await gm.DeleteNewsAsync(guild.Id, newsId, authorId: null, ct)).Should().BeTrue();
        (await gm.GetGuildNewsAsync(guild.Id, ct)).Should().BeEmpty();
    }

    // S1-43: the penalties are ExecuteUpdate of a DateTime, compared a second either side of the delay: on the three
    // providers (precision, UTC kind)
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task RemoveMember_StartsWithdrawPenalty_PersistedUntilDelayPassesAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var services = await SetupServicesAsync(time, database: (provider, await databases.CreateAsync(provider)));
        var gm = services.GetRequiredService<IGuildManager>();
        (await gm.GetJoinPenaltyAsync(1, ct)).Should().Be(new GuildJoinPenalty(0, 0));

        await gm.RemoveMemberAsync(1, ct);

        // a new scope reads it back from the database, like after a relogin
        using (var scope = services.CreateScope())
        {
            var fresh = ActivatorUtilities.CreateInstance<GuildManager>(scope.ServiceProvider);
            (await fresh.GetJoinPenaltyAsync(1, ct)).Should().Be(new GuildJoinPenalty(1, 0));
        }

        time.Advance(TimeSpan.FromDays(1) - TimeSpan.FromSeconds(1));
        (await gm.GetJoinPenaltyAsync(1, ct)).Should().Be(new GuildJoinPenalty(1, 0));
        time.Advance(TimeSpan.FromSeconds(2));
        (await gm.GetJoinPenaltyAsync(1, ct)).Should().Be(new GuildJoinPenalty(0, 0));
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task RemoveGuild_StartsWithdrawAndOwnerDisbandPenalty_ConfigurableDaysAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var services = await SetupServicesAsync(time, o => o.Guild.DisbandDelayDays = 7,
            (provider, await databases.CreateAsync(provider)));
        var gm = services.GetRequiredService<IGuildManager>();
        var guild = (await gm.GetGuildForPlayerAsync(1, ct))!;

        await gm.RemoveGuildAsync(guild.Id, ct);

        (await gm.GetJoinPenaltyAsync(1, ct)).Should().Be(new GuildJoinPenalty(1, 7));
        time.Advance(TimeSpan.FromDays(2));
        (await gm.GetJoinPenaltyAsync(1, ct)).Should().Be(new GuildJoinPenalty(0, 7));
        time.Advance(TimeSpan.FromDays(5));
        (await gm.GetJoinPenaltyAsync(1, ct)).Should().Be(new GuildJoinPenalty(0, 0));
    }

    /// <summary>A member who is offline when the guild is disbanded, or when he is removed, gets the waiting time as one who left: it is written on the database row</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task OfflineMembers_GetTheWaitingTime_WhenRemovedOrTheGuildIsDisbandedAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var services = await SetupServicesAsync(time, database: (provider, await databases.CreateAsync(provider)));
        var gm = services.GetRequiredService<IGuildManager>();
        var guild = (await gm.GetGuildForPlayerAsync(1, ct))!;
        var db = services.GetRequiredService<GameDbContext>();
        foreach (var id in new uint[] { 2, 3 })
        {
            db.Players.Add(new Player
            {
                Id = id, AccountId = Guid.NewGuid(), Name = $"Fora{id}", Empire = EEmpire.SHINSOO,
                CreatedAt = default, UpdatedAt = default, PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 1,
                Experience = 0, Gold = 0, St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = 0, PositionY = 0, Health = 1,
                Mana = 1, Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0, AvailableStatusPoints = 0,
                AvailableSkillPoints = 0
            });
        }

        await db.SaveChangesAsync(ct);
        (await gm.AddMemberAsync(guild.Id, 2, GuildConstants.DEFAULT_JOIN_RANK, ct)).Should().BeTrue();
        (await gm.AddMemberAsync(guild.Id, 3, GuildConstants.DEFAULT_JOIN_RANK, ct)).Should().BeTrue();

        (await gm.TryRemoveMemberAsync(guild.Id, 2, ct)).Should().BeTrue(); // nobody is logged in: removed from the row
        await gm.RemoveGuildAsync(guild.Id, ct);

        (await gm.GetJoinPenaltyAsync(2, ct)).Should().Be(new GuildJoinPenalty(1, 0), "removed");
        (await gm.GetJoinPenaltyAsync(3, ct)).Should().Be(new GuildJoinPenalty(1, 0), "a member of a guild that was disbanded");
        (await gm.GetJoinPenaltyAsync(1, ct)).Should().Be(new GuildJoinPenalty(1, 1), "the leader gets both");
    }

    // S2-07 (review of #167): two accepts for the last slot at once; one gets in, the guild stays at its maximum
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AddMember_TwoAtOnceForTheLastSlot_OnlyOneGetsInAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow),
            database: (provider, await databases.CreateAsync(provider)));
        var db = services.GetRequiredService<GameDbContext>();
        var guildId = (await services.GetRequiredService<IGuildManager>().GetGuildForPlayerAsync(1, ct))!.Id;
        await SeedPlayersAsync(db, 33, members: 31, guildId, ct); // Admin and 30 more: one place of the 32 is left

        // each accept in its own scope (its own context and connection), as two packets of two players
        using var scopeA = services.CreateScope();
        using var scopeB = services.CreateScope();
        var a = ActivatorUtilities.CreateInstance<GuildManager>(scopeA.ServiceProvider);
        var b = ActivatorUtilities.CreateInstance<GuildManager>(scopeB.ServiceProvider);
        var joined = await Task.WhenAll(
            Task.Run(() => a.AddMemberAsync(guildId, 32, GuildConstants.DEFAULT_JOIN_RANK, ct), ct),
            Task.Run(() => b.AddMemberAsync(guildId, 33, GuildConstants.DEFAULT_JOIN_RANK, ct), ct));

        joined.Count(x => x).Should().Be(1);
        using var check = services.CreateScope();
        (await check.ServiceProvider.GetRequiredService<GameDbContext>().GuildMembers
            .CountAsync(x => x.GuildId == guildId, ct)).Should().Be(32, "a full guild stays full");
    }

    // an older build reads the column: it is kept right, though this one never reads it
    [Fact]
    public async Task MemberLimit_TheColumnOfAnOlderBuild_IsWrittenAtFoundingAndAtEachLevelAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow));
        var gm = services.GetRequiredService<IGuildManager>();
        var db = services.GetRequiredService<GameDbContext>();
        async Task<ushort> ColumnAsync() => await db.Guilds.AsNoTracking().Select(x => x.MaxMemberCount).SingleAsync(ct);
        (await ColumnAsync()).Should().Be(32);

        await gm.AddExperienceAsync(1, 1, 600_000, ct);

        (await ColumnAsync()).Should().Be(34);
    }

    [Theory]
    [InlineData(1, 32)]
    [InlineData(2, 34)]
    [InlineData(10, 50)]
    [InlineData(18, 66)]
    [InlineData(20, 70)]
    [InlineData(25, 70)] // a longer experience table does not go past 70
    public async Task MemberLimit_FollowsTheLevel_WhateverTheRowStoredAsync(byte level, int limit)
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow));
        var gm = services.GetRequiredService<IGuildManager>();
        var db = services.GetRequiredService<GameDbContext>();
        var guildId = (await gm.GetGuildForPlayerAsync(1, ct))!.Id;
        // a row written before the rule: 32 stored at any level
        await db.Guilds.Where(x => x.Id == guildId).ExecuteUpdateAsync(x => x
            .SetProperty(g => g.Level, level).SetProperty(g => g.MaxMemberCount, (ushort)32), ct);
        await SeedPlayersAsync(db, (uint)limit + 1, members: (uint)limit - 1, guildId, ct);

        (await gm.GetGuildByIdAsync(guildId, ct))!.MaxMemberCount.Should().Be((ushort)limit);
        (await gm.AddMemberAsync(guildId, (uint)limit, GuildConstants.DEFAULT_JOIN_RANK, ct)).Should().BeTrue("the last place");
        (await gm.AddMemberAsync(guildId, (uint)limit + 1, GuildConstants.DEFAULT_JOIN_RANK, ct)).Should().BeFalse();
    }

    // the column is written for an older build: whatever it holds, no query of this one reads it
    [Theory]
    [InlineData(0)]
    [InlineData(200)]
    public async Task MemberLimit_AWrongColumn_ChangesNothingAsync(int stored)
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow));
        var gm = services.GetRequiredService<IGuildManager>();
        var db = services.GetRequiredService<GameDbContext>();
        var guildId = (await gm.GetGuildForPlayerAsync(1, ct))!.Id;
        await db.Guilds.Where(x => x.Id == guildId)
            .ExecuteUpdateAsync(x => x.SetProperty(g => g.MaxMemberCount, (ushort)stored), ct);
        await SeedPlayersAsync(db, 33, members: 31, guildId, ct);

        (await gm.GetGuildByIdAsync(guildId, ct))!.MaxMemberCount.Should().Be(32);
        (await gm.GetGuildForPlayerAsync(1, ct))!.MaxMemberCount.Should().Be(32);
        (await gm.GetGuildByNameAsync("Testificate", ct))!.MaxMemberCount.Should().Be(32);
        (await gm.AddMemberAsync(guildId, 32, GuildConstants.DEFAULT_JOIN_RANK, ct)).Should().BeTrue();
        (await gm.AddMemberAsync(guildId, 33, GuildConstants.DEFAULT_JOIN_RANK, ct)).Should().BeFalse();
    }

    [Theory]
    [InlineData(GuildWarStatus.Waiting)]
    [InlineData(GuildWarStatus.OnWar)]
    public async Task AGuildAtWar_TakesNobodyWithTheWriteAsync(GuildWarStatus status)
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow));
        var gm = services.GetRequiredService<IGuildManager>();
        var db = services.GetRequiredService<GameDbContext>();
        var guildId = (await gm.GetGuildForPlayerAsync(1, ct))!.Id;
        await SeedPlayersAsync(db, 3, members: 1, guildId, ct);
        var rival = (await gm.CreateGuildAsync("Rival", 2, ct)).Id;
        db.GuildWars.Add(new GuildWar
        {
            GuildAId = Math.Min(guildId, rival), GuildBId = Math.Max(guildId, rival), DeclaredBy = rival, Status = status,
            DeclaredAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddHours(1)
        });
        await db.SaveChangesAsync(ct);

        (await gm.AddMemberAsync(guildId, 3, GuildConstants.DEFAULT_JOIN_RANK, ct)).Should().BeFalse();
    }

    [Fact]
    public async Task MemberLimit_AGuildOverIt_KeepsItsMembersAndTakesNobodyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow));
        var gm = services.GetRequiredService<IGuildManager>();
        var db = services.GetRequiredService<GameDbContext>();
        var guildId = (await gm.GetGuildForPlayerAsync(1, ct))!.Id;
        await SeedPlayersAsync(db, 36, members: 35, guildId, ct);

        (await gm.AddMemberAsync(guildId, 36, GuildConstants.DEFAULT_JOIN_RANK, ct)).Should().BeFalse();
        var guild = (await gm.GetGuildByIdAsync(guildId, ct))!;
        (guild.Members.Length, guild.MaxMemberCount).Should().Be((35, (ushort)32));
    }

    /// <summary>Players 2 to <paramref name="last"/>, those up to <paramref name="members"/> already in the guild (the admin is 1)</summary>
    private static async Task SeedPlayersAsync(GameDbContext db, uint last, uint members, uint guildId, CancellationToken ct)
    {
        for (var id = 2u; id <= last; id++)
        {
            db.Players.Add(new Player
            {
                Id = id, AccountId = Guid.NewGuid(), Name = $"Vaga{id}", Empire = EEmpire.SHINSOO,
                CreatedAt = default, UpdatedAt = default, PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 1,
                Experience = 0, Gold = 0, St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = 0, PositionY = 0, Health = 1,
                Mana = 1, Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0, AvailableStatusPoints = 0,
                AvailableSkillPoints = 0
            });
            if (id <= members)
            {
                db.GuildMembers.Add(new Pallasite.Game.Persistence.Entities.Guilds.GuildMember
                    { PlayerId = id, GuildId = guildId, RankPosition = GuildConstants.DEFAULT_JOIN_RANK });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    // S1-40: a failure between removing and starting the penalty must leave nothing half done.
    // The second step is made to fail with a SQLite trigger.
    [Fact]
    public async Task RemoveMember_SecondStepFails_MemberStaysAndNoPenaltyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow));
        var gm = services.GetRequiredService<IGuildManager>();
        await services.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER fail_penalty BEFORE UPDATE OF GuildWithdrawnAt ON Players " +
            "BEGIN SELECT RAISE(ABORT, 'simulated failure'); END;", ct);

        var remove = () => gm.RemoveMemberAsync(1, ct);

        await remove.Should().ThrowAsync<Exception>();
        (await gm.GetGuildForPlayerAsync(1, ct)).Should().NotBeNull("the member must not leave without the penalty");
        (await gm.GetJoinPenaltyAsync(1, ct)).Should().Be(new GuildJoinPenalty(0, 0));
    }

    [Fact]
    public async Task RemoveGuild_DeleteFails_GuildStaysAndNoPenaltyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow));
        var gm = services.GetRequiredService<IGuildManager>();
        var guild = (await gm.GetGuildForPlayerAsync(1, ct))!;
        await services.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER fail_disband BEFORE DELETE ON Guilds " +
            "BEGIN SELECT RAISE(ABORT, 'simulated failure'); END;", ct);

        var remove = () => gm.RemoveGuildAsync(guild.Id, ct);

        await remove.Should().ThrowAsync<Exception>();
        (await gm.GetGuildByIdAsync(guild.Id, ct)).Should().NotBeNull();
        (await gm.GetJoinPenaltyAsync(1, ct)).Should().Be(new GuildJoinPenalty(0, 0),
            "no penalty for a guild that still exists");
    }

    [Fact]
    public async Task NewGuild_NamesItsRanksInTheLanguageOfItsFounderAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider(DateTimeOffset.UtcNow));
        var db = services.GetRequiredService<GameDbContext>();
        foreach (var id in new uint[] { 2, 3 })
        {
            db.Players.Add(new Player
            {
                Id = id, AccountId = Guid.NewGuid(), Name = "Fundador" + id, Empire = EEmpire.SHINSOO, CreatedAt = default,
                UpdatedAt = default, PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 40, Experience = 0, Gold = 0,
                St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = 0, PositionY = 0, Health = 1, Mana = 1, Stamina = 0,
                BodyPart = 0, HairPart = 0, GivenStatusPoints = 0, AvailableStatusPoints = 0, AvailableSkillPoints = 0
            });
        }

        await db.SaveChangesAsync(ct);
        var gm = services.GetRequiredService<IGuildManager>();

        var pt = await gm.CreateGuildAsync("Portuguesa", 2, Pallasite.API.Language.Pt, ct);
        var en = await gm.CreateGuildAsync("English", 3, Pallasite.API.Language.En, ct);

        var ptRanks = await gm.GetRanksAsync(pt.Id, ct);
        ptRanks[0].Name.Should().Be("Líder");
        ptRanks.Skip(1).Should().OnlyContain(r => r.Name == "Membro");
        (await gm.GetRanksAsync(en.Id, ct))[0].Name.Should().Be("Leader");
        ptRanks.Should().OnlyContain(r => r.Name.Length <= 8, "the packet takes 8 characters");
    }

    [Theory]
    [InlineData(Pallasite.API.Language.Pt)]
    [InlineData(Pallasite.API.Language.En)]
    public void OwnerLeaving_TellsToDisband_NotToHandOverTheLeadership(Pallasite.API.Language language)
    {
        Pallasite.Game.Texts.Guild.LeaveOwner.Format(language).Should().NotContainAny("liderança", "leadership");
    }

    // Founding with a fee: the guild is written first with no member (that decides the name), the founder is added with
    // the charge, a guild left without a member (a crash in between) is purged after ten minutes. On every provider.
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Founding_ReserveHoldsTheNameWithoutAMember_CompleteGivesTheLeader_AndAnOrphanIsPurgedAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var services = await SetupServicesAsync(time, database: (provider, await databases.CreateAsync(provider)));
        var db = services.GetRequiredService<GameDbContext>();
        db.Players.Add(new Player
        {
            Id = 2, AccountId = Guid.NewGuid(), Name = "Fundadora", Empire = EEmpire.SHINSOO, CreatedAt = default,
            UpdatedAt = default, PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 40, Experience = 0, Gold = 0,
            St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = 0, PositionY = 0, Health = 1, Mana = 1, Stamina = 0,
            BodyPart = 0, HairPart = 0, GivenStatusPoints = 0, AvailableStatusPoints = 0, AvailableSkillPoints = 0
        });
        await db.SaveChangesAsync(ct);
        var gm = services.GetRequiredService<IGuildManager>();

        var reserved = await gm.ReserveGuildAsync("Nova", 2, ct);
        (await gm.GetGuildByIdAsync(reserved.Id, ct))!.Members.Should().BeEmpty();
        (await gm.GetGuildForPlayerAsync(2, ct)).Should().BeNull("nobody is in it yet");
        (await gm.GetGuildByNameAsync("NOVA", ct)).Should().NotBeNull("the name is held");
        var again = () => gm.ReserveGuildAsync("NOVA", 1, ct);
        await again.Should().ThrowAsync<NameInUseException>();

        // abandoned: gone; a guild with a member is never deleted this way
        await gm.AbandonGuildAsync(reserved.Id, ct);
        (await gm.GetGuildByIdAsync(reserved.Id, ct)).Should().BeNull();
        var existing = (await gm.GetGuildForPlayerAsync(1, ct))!;
        await gm.AbandonGuildAsync(existing.Id, ct);
        (await gm.GetGuildByIdAsync(existing.Id, ct)).Should().NotBeNull();

        // completed: the leader, with the first rank, and the guild on the player's row; once only
        var second = await gm.ReserveGuildAsync("Outra", 2, ct);
        (await gm.CompleteFoundingAsync(second.Id, 2, ct)).Should().BeTrue();
        var founded = (await gm.GetGuildForPlayerAsync(2, ct))!;
        founded.Id.Should().Be(second.Id);
        founded.Members.Should().ContainSingle().Which.Id.Should().Be(2u);
        (await MarkedAsync(gm, 2)).Should().BeTrue();
        (await gm.CompleteFoundingAsync(second.Id, 2, ct)).Should().BeFalse("he is in a guild already");
        (await gm.CompleteFoundingAsync(999_999, 1, ct)).Should().BeFalse("the guild is gone");

        // an orphan older than ten minutes is purged by the next reservation; a guild with a leader is not
        var orphan = await gm.ReserveGuildAsync("Orfa", 1, ct);
        GuildManager.WaitingFoundings.TryRemove(orphan.Id, out _); // nobody waits for it: a crash left it
        time.Advance(TimeSpan.FromMinutes(11));
        await gm.ReserveGuildAsync("Seguinte", 1, ct);
        (await gm.GetGuildByIdAsync(orphan.Id, ct)).Should().BeNull();
        (await gm.GetGuildByIdAsync(second.Id, ct)).Should().NotBeNull();
        (await gm.GetGuildByIdAsync(existing.Id, ct)).Should().NotBeNull();
    }

    // A founding still waiting in the queue (a long outage of the database) is never cleaned, however old; the clean-up
    // that runs at start takes what a crash left, once it is old enough
    [Fact]
    public async Task PurgeEmptyGuilds_TakesTheOldOrphans_NeverOneWhoseFoundingWaitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var services = await SetupServicesAsync(time);
        var gm = (GuildManager)services.GetRequiredService<IGuildManager>();
        var waiting = await gm.ReserveGuildAsync("Espera", 1, ct);
        var young = await gm.ReserveGuildAsync("Nova2", 1, ct);
        GuildManager.WaitingFoundings.TryRemove(young.Id, out _);
        time.Advance(TimeSpan.FromMinutes(5));
        var crashed = await gm.ReserveGuildAsync("Crash", 1, ct);
        GuildManager.WaitingFoundings.TryRemove(crashed.Id, out _); // as after a restart: nobody waits for it
        time.Advance(TimeSpan.FromMinutes(6));

        await gm.PurgeEmptyGuildsAsync(ct);

        (await gm.GetGuildByIdAsync(waiting.Id, ct)).Should().NotBeNull("its founding still waits");
        (await gm.GetGuildByIdAsync(young.Id, ct)).Should().BeNull("older than ten minutes and nobody waits");
        (await gm.GetGuildByIdAsync(crashed.Id, ct)).Should().NotBeNull("only six minutes old");
        GuildManager.WaitingFoundings.TryRemove(waiting.Id, out _);
        await gm.PurgeEmptyGuildsAsync(ct);
        (await gm.GetGuildByIdAsync(waiting.Id, ct)).Should().BeNull("decided and old: it goes");
    }

    private static readonly (string Unit, Func<IGuildManager, CancellationToken, Task> Prepare, Func<IGuildManager, CancellationToken, Task> Run,
        Func<IGuildManager, CancellationToken, Task<bool>> Done)[] CommitUnits =
    [
        ("AddMember", (_, _) => Task.CompletedTask, (gm, ct) => gm.AddMemberAsync(1, 2, GuildConstants.DEFAULT_JOIN_RANK, ct),
            async (gm, ct) => (await gm.GetGuildByIdAsync(1, ct))!.Members.Any(x => x.Id == 2)),
        ("CompleteFounding", async (gm, ct) => await gm.ReserveGuildAsync("Outra", 2, ct), async (gm, ct) =>
            await gm.CompleteFoundingAsync((await gm.GetGuildByNameAsync("Outra", ct))!.Id, 2, ct),
            async (gm, ct) => await gm.GetGuildForPlayerAsync(2, ct) is not null),
        ("TryRemoveMember", async (gm, ct) => await gm.AddMemberAsync(1, 2, GuildConstants.DEFAULT_JOIN_RANK, ct), (gm, ct) => gm.TryRemoveMemberAsync(1, 2, ct),
            async (gm, ct) => (await gm.GetGuildByIdAsync(1, ct))!.Members.All(x => x.Id != 2)),
        ("RemoveMember", async (gm, ct) => await gm.AddMemberAsync(1, 2, GuildConstants.DEFAULT_JOIN_RANK, ct), (gm, ct) => gm.RemoveMemberAsync(2, ct),
            async (gm, ct) => (await gm.GetGuildByIdAsync(1, ct))!.Members.All(x => x.Id != 2)),
        ("Disband", (_, _) => Task.CompletedTask, (gm, ct) => gm.TryDisbandGuildAsync(1, 1, ct),
            async (gm, ct) => await gm.GetGuildByIdAsync(1, ct) is null),
    ];

    // the database step checks who asks too: what was read before it may be out of date
    [Fact]
    public async Task Disbanding_AskedByAGeneralWhoIsNotTheOwner_ChangesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider());
        await AddSecondPlayerAsync(services, ct);
        var gm = services.GetRequiredService<IGuildManager>();
        (await gm.AddMemberAsync(1, 2, GuildConstants.DEFAULT_JOIN_RANK, ct)).Should().BeTrue();
        (await gm.SetLeaderAsync(1, 2, true, ct)).Should().BeTrue();

        (await gm.TryDisbandGuildAsync(1, 2, ct)).Should().BeFalse();

        (await gm.GetGuildByIdAsync(1, ct))!.Members.Should().HaveCount(2);
        (await gm.GetJoinPenaltyAsync(2, ct)).Should().Be(new GuildJoinPenalty(0, 0));
        (await gm.TryDisbandGuildAsync(1, 1, ct)).Should().BeTrue("the owner can");
    }

    public static TheoryData<string> CommitUnitNames => [.. CommitUnits.Select(x => x.Unit)];

    [Theory]
    [MemberData(nameof(CommitUnitNames))]
    public async Task AUnitWhoseCommitIsRefusedAsBusyOnce_IsTriedAgain_AndDoesItOnceAsync(string unit)
    {
        var ct = TestContext.Current.CancellationToken;
        var commits = new CommitFailures();
        var services = await SetupServicesAsync(new FakeTimeProvider(), interceptors: commits);
        await AddSecondPlayerAsync(services, ct);
        var gm = services.GetRequiredService<IGuildManager>();
        var u = CommitUnits.Single(x => x.Unit == unit);
        await u.Prepare(gm, ct);
        commits.Refusals = 1;

        await u.Run(gm, ct);

        commits.Refused.Should().Be(1);
        (await u.Done(gm, ct)).Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(CommitUnitNames))]
    public async Task AUnitWhoseCommitIsAlwaysRefusedAsBusy_LeavesNothingHalfDoneAsync(string unit)
    {
        var ct = TestContext.Current.CancellationToken;
        var commits = new CommitFailures();
        var services = await SetupServicesAsync(new FakeTimeProvider(), interceptors: commits);
        await AddSecondPlayerAsync(services, ct);
        var gm = services.GetRequiredService<IGuildManager>();
        var u = CommitUnits.Single(x => x.Unit == unit);
        await u.Prepare(gm, ct);
        commits.Refusals = 100;

        var run = () => u.Run(gm, ct);
        await run.Should().ThrowAsync<Microsoft.Data.Sqlite.SqliteException>();

        commits.Refusals = 0;
        (await u.Done(gm, ct)).Should().BeFalse("the rolled back unit changed nothing");
    }

    [Fact]
    public async Task ATransactionThatSavesWhatWasTrackedBeforeIt_Throws_AndCommitsNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var services = await SetupServicesAsync(new FakeTimeProvider());
        var db = services.GetRequiredService<GameDbContext>();
        var guild = await db.Guilds.FirstAsync(ct); // tracked before the work
        var name = guild.Name;

        var work = () => TransientFailures.TransactionAsync(db, async () =>
        {
            guild.Name = "Changed";
            await db.SaveChangesAsync(ct); // a second try would not write it again
            return true;
        }, ct);

        (await work.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("tracked before");
        db.ChangeTracker.Clear();
        (await db.Guilds.AsNoTracking().FirstAsync(ct)).Name.Should().Be(name, "nothing was committed");
    }

    private static async Task AddSecondPlayerAsync(ServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<GameDbContext>();
        db.Players.Add(new Player
        {
            Id = 2, AccountId = Guid.NewGuid(), Name = "Segundo", Empire = EEmpire.SHINSOO, CreatedAt = default,
            UpdatedAt = default, PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 40, Experience = 0, Gold = 0,
            St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = 0, PositionY = 0, Health = 1, Mana = 1, Stamina = 0,
            BodyPart = 0, HairPart = 0, GivenStatusPoints = 0, AvailableStatusPoints = 0, AvailableSkillPoints = 0
        });
        await db.SaveChangesAsync(ct);
    }

    private static async Task<IGuildManager> SetupGuildAsync()
    {
        var services = await SetupServicesAsync(new FakeTimeProvider());
        return services.GetRequiredService<IGuildManager>();
    }

    /// <param name="database">Provider and connection string; the SQLite test.db by default</param>
    private static async Task<ServiceProvider> SetupServicesAsync(TimeProvider time,
        Action<GameOptions>? configure = null, (DatabaseProvider Provider, string ConnectionString)? database = null,
        params IInterceptor[] interceptors)
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddSingleton(time);
        serviceCollection.Configure<GameOptions>(o => configure?.Invoke(o));
        serviceCollection.AddOptions<DatabaseOptions>(HostingOptions.MODE_GAME).Configure(x =>
        {
            x.Provider = database?.Provider ?? DatabaseProvider.SQLITE;
            x.ConnectionString = database?.ConnectionString ?? "Data Source=test.db";
        });
        var guildExperienceManager = Substitute.For<IGuildExperienceManager>();
        guildExperienceManager.GetNeededExperience(1).Returns(600_000u);
        guildExperienceManager.GetNeededExperience(2).Returns(1_800_000u);
        guildExperienceManager.MaxLevel.Returns((byte)3);
        foreach (var interceptor in interceptors) serviceCollection.AddSingleton(interceptor);
        var services = serviceCollection
            .AddLogging()
            .AddGameDatabase()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton(guildExperienceManager)
            .AddSingleton<IGuildManager, GuildManager>()
            .BuildServiceProvider();

        var gm = services.GetRequiredService<IGuildManager>();
        var db = services.GetRequiredService<GameDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync(); // contains admin user
        await gm.CreateGuildAsync("Testificate", 1);
        return services;
    }
}