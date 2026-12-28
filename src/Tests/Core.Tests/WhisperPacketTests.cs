using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Packets;
using Xunit;

namespace Core.Tests;

/// <summary>TPacketGCWhisper (GC 0x22): header, total size (2), type, the name in 25, then the line; type 5 is a staff member's</summary>
public class WhisperPacketTests
{
    [Fact]
    public void AStaffLine_IsWrittenByteForByte()
    {
        var packet = new WhisperOutcoming { Type = WhisperType.STAFF, NameFrom = "Ana", Message = "oi" };

        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);

        bytes.Should().Equal(
        [
            0x22, 32, 0, 5,
            (byte)'A', (byte)'n', (byte)'a', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            (byte)'o', (byte)'i', 0,
        ]);
    }
}
