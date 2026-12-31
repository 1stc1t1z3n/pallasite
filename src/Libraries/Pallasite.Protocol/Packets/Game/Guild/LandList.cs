using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>One plot of <see cref="LandList"/>, 24 bytes. An owner of 0 is a free plot</summary>
public class LandElement
{
    [Field(0)] public uint Id { get; set; }
    [Field(1)] public uint X { get; set; }
    [Field(2)] public uint Y { get; set; }
    [Field(3)] public uint Width { get; set; }
    [Field(4)] public uint Height { get; set; }
    [Field(5)] public uint GuildId { get; set; }
}

/// <summary>The plots of a map and who owns them (GC 130): header, total size, 24 bytes a plot (docs/design/guilds/guild-land.md)</summary>
[Packet(0x82, EDirection.OUTGOING)]
[PacketGenerator]
public partial class LandList
{
    // the whole packet: header (1), size (2), 24 bytes a plot
    [Field(0)] public ushort Size => (ushort)(3 + 24 * Lands.Length);
    [Field(1)] public LandElement[] Lands { get; set; } = [];
}
