using AwesomeAssertions;
using NSubstitute;
using Pallasite.API.Game.Guild;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>
/// Two announcements for one member (he is expelled, then the guild changes) start two refreshes; the one that began last has the newest read of the database,
/// and the older one must not overwrite it when it ends later.
/// </summary>
public sealed class GuildRefreshOrderTests
{
    [Fact]
    public async Task ARefreshThatBeganEarlierAndEndsLater_DoesNotOverwriteTheNewerOne()
    {
        var older = new TaskCompletionSource<GuildData?>();
        var newer = new TaskCompletionSource<GuildData?>();
        var guilds = Substitute.For<IGuildManager>();
        guilds.GetGuildForPlayerAsync(Arg.Any<uint>(), Arg.Any<CancellationToken>()).Returns(older.Task, newer.Task);
        using var world = new TickWorld(0, 1, guilds: guilds);
        var player = world.Players[0];

        var first = player.RefreshGuildAsync(); // read before he was expelled: "in guild 7"
        var second = player.RefreshGuildAsync(); // read after: "no guild"
        newer.SetResult(null);
        await second;
        older.SetResult(new GuildData { Id = 7, Name = "Antiga" });
        await first;

        player.Guild.Should().BeNull("the newer read said that he has no guild");
        player.Player.GuildId.Should().BeNull();
    }
}
