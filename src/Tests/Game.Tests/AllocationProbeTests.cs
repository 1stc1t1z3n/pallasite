using AwesomeAssertions;
using Xunit;

namespace Game.Tests;

public class AllocationProbeTests
{
    [Fact]
    public void WhatIsAllocated_IsCounted() =>
        AllocationProbe.Bytes(static () => GC.KeepAlive(new byte[1000])).Should().BeInRange(1000, 1100);

    [Fact]
    public void ACountThatAGcAlwaysEnds_IsStillCounted_AndTheNextOneIsExact()
    {
        AllocationProbe.Bytes(static () =>
        {
            GC.KeepAlive(new byte[1000]);
            GC.Collect();
        }).Should().BeGreaterThanOrEqualTo(1000);

        AllocationProbe.Bytes(static () => { }).Should().Be(0);
    }

    [Fact]
    public void ARegionThatSomebodyLeftOpen_DoesNotBreakTheCount()
    {
        // "The NoGCRegion mode was already in progress": CI met it with no other user of regions
        AllocationProbe.LeaveARegionOpen();

        AllocationProbe.Bytes(static () => { }).Should().Be(0);
    }

    [Fact]
    public void ACountThatThrows_LeavesNoRegionOpen()
    {
        var broken = () => AllocationProbe.Bytes(static () => throw new NotSupportedException());

        broken.Should().Throw<NotSupportedException>();
        AllocationProbe.Bytes(static () => { }).Should().Be(0);
    }
}
