using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using Pallasite.Caching.InMemory;
using Pallasite.Core.Networking;
using Xunit;

namespace Core.Tests;

/// <summary>The limits per hour and per day: steady use below the limit is never refused, and one that is over it starts over with the next window.</summary>
public class CountWindowTests
{
    private readonly InMemoryRedisStore _store = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));

    private async Task<bool> AllowedAsync(TimeSpan window, int limit) => await CountWindow.CountAsync(_store, "test", window, _time.GetUtcNow()) <= limit;

    [Fact]
    public async Task SteadyUse_OverTwoDays_IsNeverRefusedAsync()
    {
        // 8 an hour with 10 allowed, and never an hour without a call: a count whose expiry starts again at each call would only grow
        for (var i = 0; i < 2 * 24 * 8; i++)
        {
            (await AllowedAsync(TimeSpan.FromHours(1), 10)).Should().BeTrue($"call {i}");
            _time.Advance(TimeSpan.FromMinutes(7.5));
        }
    }

    [Fact]
    public async Task ABurst_IsRefused_AndTheRefusedCallsDoNotCountInTheNextWindowAsync()
    {
        for (var i = 0; i < 10; i++) (await AllowedAsync(TimeSpan.FromDays(1), 10)).Should().BeTrue();
        for (var i = 0; i < 500; i++)
        {
            (await AllowedAsync(TimeSpan.FromDays(1), 10)).Should().BeFalse();
            _time.Advance(TimeSpan.FromMinutes(1)); // insisting to the end of the day changes nothing
        }

        _time.SetUtcNow(new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero));
        (await AllowedAsync(TimeSpan.FromDays(1), 10)).Should().BeTrue();
    }

    [Fact]
    public async Task TheHourAndTheDay_OfOneName_AreTwoCountsAsync()
    {
        (await CountWindow.CountAsync(_store, "test", TimeSpan.FromHours(1), _time.GetUtcNow())).Should().Be(1);
        (await CountWindow.CountAsync(_store, "test", TimeSpan.FromDays(1), _time.GetUtcNow())).Should().Be(1);
        (await _store.GetAsync<int>(CountWindow.Key("test", TimeSpan.FromHours(1), _time.GetUtcNow()))).Should().Be(1);
    }
}
