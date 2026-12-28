using AwesomeAssertions;
using Pallasite.API.Packets;
using Xunit;

namespace Core.Tests;

/// <summary>TPacketGCNPCPosition (GC 115): header, total size (2), number (2), then 34 bytes an entry (type, name in 25, x, y)</summary>
public class NpcPositionPacketTests
{
    [Fact]
    public void TwoMarks_AreWrittenByteForByte()
    {
        var packet = new NpcPositionList
        {
            Entries =
            [
                new NpcPosition { Type = 1, Name = "Ana", X = 0x01020304, Y = 5 },
                new NpcPosition { Type = 9, Name = "Joan", X = 6, Y = 7 },
            ]
        };

        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);

        bytes.Should().Equal(
        [
            0x73, 73, 0, 2, 0,
            1, (byte)'A', (byte)'n', (byte)'a', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 4, 3, 2, 1, 5, 0, 0, 0,
            9, (byte)'J', (byte)'o', (byte)'a', (byte)'n', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 6, 0, 0, 0, 7, 0, 0, 0,
        ]);
    }
}
