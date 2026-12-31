#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)
using AwesomeAssertions;
using Core.Persistence;
using Game.Tests.Extensions;
using Pallasite.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Core.Models;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Xunit;

namespace Game.Tests;

// an experience donation is one write unit: the donor's charge and the guild's credit, both or neither
public partial class ItemDropPersistenceTests
{
    /// <summary>A guild of these donors, who spent nothing yet</summary>
    private async Task<uint> GuildOfDonorsAsync(byte level, uint experience, params uint[] donors)
    {
        var now = DateTime.UtcNow;
        var guild = new Guild
        {
            Name = "Donor" + Guid.NewGuid().ToString("N")[..6], OwnerId = PLAYER_ID, Level = level, Experience = experience, Spirit = 5,
            CreatedAt = now, UpdatedAt = now, Ranks = [new GuildRank { Position = 15, Name = "r" }],
            Members = [.. donors.Select(id => new GuildMember { PlayerId = id, RankPosition = 15 })]
        };
        _db.Guilds.Add(guild);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();
        return guild.Id;
    }

    /// <summary>Level 1 needs 300, level 2 needs 500, level 3 is the last</summary>
    private static GuildDonation Donation(uint guild, uint amount, uint spentBefore = 0)
    {
        var table = Substitute.For<IGuildExperienceManager>();
        table.MaxLevel.Returns((byte)3);
        table.GetNeededExperience(1).Returns(300u);
        table.GetNeededExperience(2).Returns(500u);
        return new GuildDonation(guild, amount, spentBefore, (l, e, a) => GuildManager.Absorb(table, l, e, a));
    }

    /// <summary>Queues the donation of a player who keeps <paramref name="left"/> experience; false when the unit is refused</summary>
    private async Task<bool> DonateAsync(uint player, uint left, GuildDonation donation)
    {
        try
        {
            await Queue.DonateGuildExperienceAsync(
                new PlayerData { Id = player, Name = $"D{player}", Empire = EEmpire.CHUNJO, Experience = left }, donation, null);
            return true;
        }
        catch (StorageConflictException)
        {
            return false;
        }
    }

    private async Task<(byte Level, uint Experience, int? Spirit, uint Spent, uint Player)> DonationRowsAsync(uint guild, uint player)
    {
        var ct = TestContext.Current.CancellationToken;
        _db.ChangeTracker.Clear();
        var row = await _db.Guilds.AsNoTracking().Where(x => x.Id == guild).SingleAsync(ct);
        return (row.Level, row.Experience, row.Spirit,
            await _db.GuildMembers.AsNoTracking().Where(x => x.GuildId == guild && x.PlayerId == player).Select(x => x.SpentExperience).SingleOrDefaultAsync(ct),
            await _db.Players.AsNoTracking().Where(x => x.Id == player).Select(x => x.Experience).SingleAsync(ct));
    }

    // a removal of a member locks the guild's row and then the player's: a write of the guild takes them in the same order, also
    // behind another player's row in the same batch. And it locks before it reads anything
    [Theory]
    [InlineData("donation")]
    [InlineData("spirit")]
    [InlineData("claim")]
    [InlineData("money")]
    public async Task AWriteOfTheGuild_LocksItsRowFirstInTheBatchAsync(string write)
    {
        var ct = TestContext.Current.CancellationToken;
        await AddPlayerRowAsync(2, "Outro");
        var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID);
        var (entered, release) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        _commits.Before = async () =>
        {
            entered.SetResult();
#pragma warning disable VSTHRD003 // the test completes it
            await release.Task;
#pragma warning restore VSTHRD003
        };
        // the writer is held on this one, so that what is queued next is one batch
        Queue.SavePlayer(new PlayerData { Id = 2, Name = "Outro", Empire = EEmpire.CHUNJO }, null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        List<string> commands = [];
        var guilds = WriteFailures.Matches("UPDATE", "Guilds");
        _writeFailures.When(command =>
        {
            commands.Add(guilds(command) ? "guild" : command.CommandText);
            return false;
        });

        Queue.SavePlayer(new PlayerData { Id = 2, Name = "Outro", Empire = EEmpire.CHUNJO, Experience = 1 }, null);
        var written = write == "donation" ? DonateAsync(PLAYER_ID, 50, Donation(guild, 200)) : Task.FromResult(true);
        if (write == "spirit") Queue.FillGuildSpirit(PLAYER_ID, guild, 1, null);
        if (write == "claim")
        {
            Queue.ExpectStorage(Guid.NewGuid(), PLAYER_ID, [], [], [0], null); // checked before the claim, by a plain read
            Queue.ClaimGuildLand(PLAYER_ID, 1, guild, DateTime.UtcNow, null);
        }
        if (write == "money") written = MoveMoneyAsync(PLAYER_ID, 0, Money(guild, 100));
        release.SetResult();
        await written;
        await Queue.FlushAsync();
        _writeFailures.Stop();

        commands.Should().HaveElementAt(0, "guild");
        if (write == "claim") (await PlotsAsync()).Should().Equal((1u, guild));
    }

    // two game servers on one database: the second waits for the guild while the first commits, and counts from what it left
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task TwoCoresDonatingAtOnce_BothAreCountedAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await AddPlayerRowAsync(2, "Segundo");
        var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID, 2);
        using var elsewhere = new WriteBehindQueue(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WriteBehindQueue>.Instance);
        Task? second = null;
        var waited = false;
        _commits.Before = async () =>
        {
            second = elsewhere.DonateGuildExperienceAsync(new PlayerData { Id = 2, Name = "D2", Empire = EEmpire.CHUNJO, Experience = 60 },
                Donation(guild, 200), null);
            waited = await Task.WhenAny(second, Task.Delay(1000, ct)) != second;
        };

        (await DonateAsync(PLAYER_ID, 50, Donation(guild, 200))).Should().BeTrue();
        await second!;

        waited.Should().BeTrue($"{provider}: the guild's row is held until the first commits");
        var (first, other) = (await DonationRowsAsync(guild, PLAYER_ID), await DonationRowsAsync(guild, 2));
        (first.Level, first.Experience).Should().Be(((byte)2, 100u), $"{provider}: 200 and 200, level 1 taking 300");
        (first.Spent, other.Spent).Should().Be((200u, 200u));
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AMemberRemovedWhileHisDonationIsWritten_EndsWithBothDoneOrTheDonationRefusedAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        for (var round = 0; round < 5; round++)
        {
            var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID);
            using var scope = _services.CreateScope();
            var manager = ActivatorUtilities.CreateInstance<GuildManager>(scope.ServiceProvider);
            var before = (await DonationRowsAsync(guild, PLAYER_ID)).Player;

            var donating = Task.Run(() => DonateAsync(PLAYER_ID, 50 + (uint)round, Donation(guild, 200)), ct);
            var removing = Task.Run(() => manager.TryRemoveMemberAsync(guild, PLAYER_ID, ct), ct);
            var (donated, removed) = (await donating, await removing);

            removed.Should().BeTrue();
            var rows = await DonationRowsAsync(guild, PLAYER_ID);
            (rows.Experience, rows.Player).Should().Be(donated ? (200u, 50 + (uint)round) : (0u, before), $"{provider}: taken with the credit, or neither");
            (await _db.GuildMembers.AnyAsync(x => x.PlayerId == PLAYER_ID, ct)).Should().BeFalse();
        }
    }

    [Fact]
    public async Task ADonation_ChargesAndCreditsTogether_AndOneAlreadyMadeIsNotMadeTwiceAsync()
    {
        var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID);

        (await DonateAsync(PLAYER_ID, 50, Donation(guild, 200))).Should().BeTrue();
        (await DonateAsync(PLAYER_ID, 50, Donation(guild, 200))).Should().BeTrue("the same write again, after a commit that was not answered");

        (await DonationRowsAsync(guild, PLAYER_ID)).Should().Be(((byte)1, 200u, 5, 200u, 50u));
    }

    [Fact]
    public async Task ADonationThatGoesUpTwoLevels_FillsTheSpirit_AndCountsBothAsync()
    {
        var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID);

        (await DonateAsync(PLAYER_ID, 0, Donation(guild, 800))).Should().BeTrue();

        (await DonationRowsAsync(guild, PLAYER_ID)).Should().Be(((byte)3, 0u, null, 800u, 0u));
        var row = await _db.Guilds.AsNoTracking().SingleAsync(x => x.Id == guild, TestContext.Current.CancellationToken);
        row.MaxMemberCount.Should().Be(36);
        GuildSkills.PointsFree(row.Level, [0, 0, 0, 0, 0, 0]).Should().Be(2);
    }

    [Fact]
    public async Task ADonationOfSomeoneWhoIsNoMember_IsRefusedWholeAsync()
    {
        var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID);
        await AddPlayerRowAsync(2, "Fora");

        (await DonateAsync(2, 50, Donation(guild, 200))).Should().BeFalse();

        var rows = await DonationRowsAsync(guild, 2);
        (rows.Experience, rows.Player).Should().Be((0u, 0u), "neither the credit nor the player's row of the unit");
    }

    [Fact]
    public async Task TwoDonorsForTheLastRoom_OneIsTakenWholeAndTheOtherRefusedAsync()
    {
        await AddPlayerRowAsync(2, "Segundo");
        var guild = await GuildOfDonorsAsync(2, 300, PLAYER_ID, 2); // 200 left to the last level

        var results = await Task.WhenAll(DonateAsync(PLAYER_ID, 50, Donation(guild, 200)), DonateAsync(2, 60, Donation(guild, 200)));

        results.Count(x => x).Should().Be(1);
        var (first, second) = (await DonationRowsAsync(guild, PLAYER_ID), await DonationRowsAsync(guild, 2));
        (first.Level, first.Experience).Should().Be(((byte)3, 0u));
        (first.Spent + second.Spent).Should().Be(200u);
        (first.Player, second.Player).Should().Be(results[0] ? (50u, 0u) : (0u, 60u), "only the one taken was charged");
    }
}
