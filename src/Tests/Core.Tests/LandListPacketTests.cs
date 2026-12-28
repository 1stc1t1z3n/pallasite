using AwesomeAssertions;
using Pallasite.API.Packets.Guild;
using Xunit;

namespace Core.Tests;

/// <summary>GC 130, the list of plots: header, total size (2), then 24 bytes a plot (id, x, y, width, height, owner guild)</summary>
public class LandListPacketTests
{
    [Fact]
    public void TwoPlots_AreWrittenByteForByte()
    {
        var packet = new LandList
        {
            Lands =
            [
                new LandElement { Id = 1, X = 0x01020304, Y = 5, Width = 3000, Height = 4000, GuildId = 7 },
                new LandElement { Id = 2, X = 6, Y = 7, Width = 8, Height = 9, GuildId = 0 },
            ]
        };

        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);

        bytes.Should().Equal(
            130, 51, 0,
            1, 0, 0, 0, 4, 3, 2, 1, 5, 0, 0, 0, 0xB8, 0x0B, 0, 0, 0xA0, 0x0F, 0, 0, 7, 0, 0, 0,
            2, 0, 0, 0, 6, 0, 0, 0, 7, 0, 0, 0, 8, 0, 0, 0, 9, 0, 0, 0, 0, 0, 0, 0);
    }
}
