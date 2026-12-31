using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API;
using Pallasite.Caching.InMemory;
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

    [Fact]
    public async Task APairKeptWithItsSession_StillOpensAfterMoreThanADay()
    {
        var time = new FakeTimeProvider();
        var store = new InMemoryRedisStore { Time = time };
        var cache = Substitute.For<ICacheManager>();
        cache.Shared.Returns(store);
        using var marks = new MarkService(cache, null!, null!, time);
        var account = Guid.NewGuid();
        await store.SetAsync($"account:token:{account}", 7u);
        var kept = await marks.IssueAsync(account, 7);
        var left = await marks.IssueAsync(account, 7);

        for (var hours = 0; hours < 72; hours += 12)
        {
            time.Advance(TimeSpan.FromHours(12));
            await marks.KeepAsync(kept, account, 7);
        }

        (await marks.OpenAsync(kept.Handle, kept.Key)).Session.Should().Be((account, 7u));
        (await marks.OpenAsync(left.Handle, left.Key)).Should().Be((false, null), "not kept, so no longer known: no wrong pair either");
        (await marks.OpenAsync(kept.Handle, kept.Key + 1)).Wrong.Should().BeTrue();
    }
}
