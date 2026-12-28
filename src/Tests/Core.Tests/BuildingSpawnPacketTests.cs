using AwesomeAssertions;
using Pallasite.Game.Lands;
using Xunit;

namespace Core.Tests;

/// <summary>A guild building is GC 1 (TPacketGCCharacterAdd) with kind 5, its number as race and the two other turns in the affect words</summary>
public class BuildingSpawnPacketTests
{
    [Fact]
    public void ABuilding_IsWrittenByteForByte()
    {
        var packet = BuildingEntity.Seen(0x01020304, 14043, 470000, 960000, 90f, 1, -1);

        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);

        bytes.Should().Equal(
            0x01, 4, 3, 2, 1,
            0, 0, 0, 0, 0, 0, 0, 0, // no level, no AI flag
            0, 0, 0xB4, 0x42, // 90 degrees
            0xF0, 0x2B, 0x07, 0, 0x00, 0xA6, 0x0E, 0, 0, 0, 0, 0,
            5, 0xDB, 0x36, 0, 0, 0, // kind, race, no speeds, no state
            1, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF);
    }
}
