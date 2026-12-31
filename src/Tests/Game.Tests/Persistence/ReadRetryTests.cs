using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.World;
using Pallasite.API.Core.Models;
using Pallasite.Core.Event;
using Pallasite.Game;
using Xunit;

namespace Game.Tests;

public class ReadRetryTests
{
    [Theory]
    [InlineData(0u, 1, 10.0)]
    [InlineData(0u, 2, 20.0)]
    [InlineData(0u, 3, 40.0)]
    [InlineData(0u, 4, 55.0)]
    [InlineData(0u, 1000, 55.0)]
    [InlineData(7u, 1, 10.7)]
    [InlineData(57u, 2, 20.7)]
    [InlineData(49u, 9, 59.9)]
    public void Delay_GrowsWithTheFailures_AndSpreadsTheCharacters(uint character, int failures, double seconds) =>
        ReadRetry.Delay(character, failures).Should().Be(TimeSpan.FromSeconds(seconds));

    [Fact]
    public void Delay_StaysUnderAMinute_HoweverManyFailures()
    {
        for (var failures = 4; failures <= 100; failures++)
        {
            for (var character = 0u; character < 50; character++) ReadRetry.Delay(character, failures).Should().BeLessThan(TimeSpan.FromSeconds(60));
        }
    }

    [Fact]
    public void Again_WaitsLongerAfterEachFailure_UntilAReadSucceeds()
    {
        var events = new EventSystem();
        var retry = new ReadRetry(events);
        var player = Substitute.For<IPlayerEntity>();
        player.Player.Returns(new PlayerData { Id = 7 });
        var reads = 0;
        Task ReadAsync()
        {
            reads++;
            return Task.CompletedTask;
        }

        void Pass(double seconds) => events.Update(new TickContext(null!, TimeSpan.FromSeconds(seconds), default));

        foreach (var wait in new[] { 10.7, 20.7, 40.7 })
        {
            retry.Again(player, ReadAsync);
            retry.Again(player, ReadAsync); // one waits already
            var before = reads;
            Pass(wait - 0.1);
            reads.Should().Be(before);
            Pass(0.2);
            reads.Should().Be(before + 1);
        }

        retry.Done(player);
        retry.Again(player, ReadAsync);
        Pass(10.8);
        reads.Should().Be(4, "after a success the wait is the shortest again");
    }
}
