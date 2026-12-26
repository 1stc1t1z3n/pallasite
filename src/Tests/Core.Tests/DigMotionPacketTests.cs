using AwesomeAssertions;
using Core.Tests.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Packets;
using Pallasite.Extensions;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

/// <summary>TPacketGCDigMotion of the original client (header 134): byte header, uint32 vid, uint32 target vid, byte count: 10 bytes, no padding</summary>
public class DigMotionPacketTests
{
    private readonly IPacketSerializer _serializer = new ServiceCollection()
        .AddCoreServices(new ConfigurationBuilder().Build())
        .AddSingleton<IPacketSerializer, DefaultPacketSerializer>()
        .AddPallasiteTestLogger()
        .BuildServiceProvider().GetRequiredService<IPacketSerializer>();

    [Fact]
    public void TheBytes_AreTheOriginalsTenBytes()
    {
        var bytes = _serializer.Serialize(new DigMotion { Vid = 0x01020304, TargetVid = 0x0A0B0C0D, Count = 9 });

        bytes.Should().Equal(0x86, 0x04, 0x03, 0x02, 0x01, 0x0D, 0x0C, 0x0B, 0x0A, 0x09);
    }
}
