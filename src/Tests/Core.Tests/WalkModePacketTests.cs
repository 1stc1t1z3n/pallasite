using AwesomeAssertions;
using Pallasite.API.Packets;
using Xunit;

namespace Core.Tests;

public class WalkModePacketTests
{
    [Fact]
    public void WalkMode_IsTheSixBytesOfTheClient()
    {
        var packet = new WalkMode { Vid = 0x01020304, Mode = WalkMode.Walk };
        var bytes = new byte[packet.GetSize()];

        packet.Serialize(bytes);

        bytes.Should().Equal(0x6F, 4, 3, 2, 1, 1);
    }
}
