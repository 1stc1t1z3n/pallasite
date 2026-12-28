using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API;
using Pallasite.Game.Marks;
using Xunit;

namespace Game.Tests;

public class MarkServiceTests
{
    [Fact]
    public async Task TheCounts_AreLetGo_WhenTheMinuteIsOver()
    {
        var time = new FakeTimeProvider();
        using var marks = new MarkService(Substitute.For<ICacheManager>(), null!, null!, time);
        for (var i = 0; i < 3; i++) await marks.MayAskAsync(Guid.NewGuid(), 1);
        marks.Release(Guid.NewGuid());
        marks.Held.Should().Be(3);

        time.Advance(TimeSpan.FromMinutes(1));
        await marks.MayAskAsync(Guid.NewGuid(), 1);

        marks.Held.Should().Be(1);
    }
}
