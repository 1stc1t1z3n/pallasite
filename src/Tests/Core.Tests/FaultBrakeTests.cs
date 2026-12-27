using System.Net;
using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using Pallasite.Core.Networking;
using Xunit;

namespace Core.Tests;

public class FaultBrakeTests
{
    private readonly FakeTimeProvider _time = new();

    private FaultBrake Brake(int addresses = 3) => new(addresses, TimeSpan.FromSeconds(10), _time);

    private static IPAddress Address(int n) => IPAddress.Parse($"10.0.0.{n}");

    private static List<FaultVerdict> Over(FaultBrake brake, params int[] addresses) =>
        addresses.Select(n => brake.Over(Address(n))).ToList();

    [Fact]
    public void ManyAddresses_OnlyTheBrakesNumberIsClosed_AndItSaysSoOnce()
    {
        var verdicts = Over(Brake(), 1, 2, 3, 4, 5, 6, 1);

        verdicts.Should().Equal(FaultVerdict.Close, FaultVerdict.Close, FaultVerdict.Close,
            FaultVerdict.Trip, FaultVerdict.Braked, FaultVerdict.Braked, FaultVerdict.Braked);
    }

    [Fact]
    public void OneAddressWithManyConnections_DoesNotPutItOn()
    {
        var verdicts = Over(Brake(), Enumerable.Repeat(1, 50).ToArray());

        verdicts.Should().AllBeEquivalentTo(FaultVerdict.Close);
    }

    [Fact]
    public void TheAddressesOfAWindowThatEnded_DoNotCount()
    {
        var brake = Brake();
        Over(brake, 1, 2, 3);

        _time.Advance(TimeSpan.FromSeconds(10));
        var verdicts = Over(brake, 4, 5, 6);

        verdicts.Should().AllBeEquivalentTo(FaultVerdict.Close);
    }

    [Fact]
    public void ItStaysOn_UntilAWholeWindowPassesWithNoneOverTheLimit()
    {
        var brake = Brake();
        Over(brake, 1, 2, 3, 4);

        for (var i = 0; i < 5; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(9));
            brake.Over(Address(9)).Should().Be(FaultVerdict.Braked);
        }

        _time.Advance(TimeSpan.FromSeconds(10));

        brake.Over(Address(9)).Should().Be(FaultVerdict.Close);
    }

    [Fact]
    public void Zero_IsNoBrake()
    {
        var verdicts = Over(Brake(0), Enumerable.Range(1, 50).ToArray());

        verdicts.Should().AllBeEquivalentTo(FaultVerdict.Close);
    }
}
