using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Pallasite;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Packets;
using Pallasite.Core.Networking;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

/// <summary>
/// The times in the packets are 32-bit milliseconds that wrap, as the original's: after 2^32 ms (49.7 days) of uptime a cast
/// of the double stopped at uint.MaxValue, and a handshake compared the whole uptime with the wrapped time the client sent back
/// </summary>
public class WireTimeTests
{
    private const long Wrap = 1L << 32;

    [Theory]
    [InlineData(0, 0u)]
    [InlineData(Wrap - 1, uint.MaxValue)]
    [InlineData(Wrap, 0u)]
    [InlineData(Wrap + 1500, 1500u)]
    public void TheWireTime_WrapsAt2To32Milliseconds(long milliseconds, uint wire)
    {
        ServerClock.WireMilliseconds(TimeSpan.FromMilliseconds(milliseconds)).Should().Be(wire);
    }

    [Fact]
    public void TheDifference_OfTwoWireTimes_HoldsAcrossTheWrap()
    {
        ServerClock.WireDifference(20, uint.MaxValue - 9).Should().Be(30);
        ServerClock.WireDifference(uint.MaxValue - 9, 20).Should().Be(-30);
    }

    [Theory]
    [InlineData(Wrap - 1000)]
    [InlineData(Wrap + 1000)]
    public void AHandshake_Ends_OnEachSideOfTheWrap(long uptimeMs)
    {
        var time = new FakeTimeProvider();
        var clock = new ServerClock(time);
        time.Advance(TimeSpan.FromMilliseconds(uptimeMs));
        using var connection = new ClockConnection(clock);
        connection.StartHandshake();
        var sent = ServerClock.WireMilliseconds(clock.Elapsed); // what the handshake carried
        time.Advance(TimeSpan.FromMilliseconds(10)); // the answer comes 10 ms later, with 5 ms of delta: 5 ms off

        connection.HandleHandshake(new GcHandshakeData
        {
            Handshake = connection.Handshake, Time = TimeSpan.FromMilliseconds(sent), Delta = TimeSpan.FromMilliseconds(5),
        }).Should().BeTrue();

        connection.Finished.Should().BeTrue();
    }

    private sealed class ClockConnection(ServerClock clock)
        : Connection(NullLogger.Instance, new NoPackets(), new HostingOptions())
    {
        public bool Finished { get; private set; }
        protected override bool FlushesWithTheTick() => true; // sends only queue: no socket here
        protected override void OnHandshakeFinished() => Finished = true;
        protected override Task OnCloseAsync(bool expected = true) => Task.CompletedTask;
        protected override Task OnReceiveAsync(IPacketSerializable packet) => Task.CompletedTask;
        protected override ServerClock GetClock() => clock;
    }

    private sealed class NoPackets : IPacketReader
    {
        public async IAsyncEnumerable<object> EnumerateAsync(Stream stream,
            [EnumeratorCancellation] CancellationToken token = default)
        {
            await Task.Delay(Timeout.Infinite, token);
            yield break;
        }
    }
}
