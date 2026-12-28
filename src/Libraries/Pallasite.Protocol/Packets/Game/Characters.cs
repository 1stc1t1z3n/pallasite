using Pallasite.Networking;

namespace Pallasite.API.Packets;

[Packet(0x20, EDirection.OUTGOING)]
[PacketGenerator]
public partial class Characters : ISensitivePacket
{
    [Field(0, ArrayLength = 4)]
    public Character[] CharacterList { get; set; } = new Character[4]
    {
        new Character(), new Character(), new Character(), new Character()
    };

    [Field(1, ArrayLength = 4)] public uint[] GuildIds { get; set; } = new uint[4];

    [Field(2, ArrayLength = 4, Length = 13)]
    public string[] GuildNames { get; set; } = new string[4];

    /// <summary>The handle of the pair that opens the guild mark connection (<see cref="Guild.MarkLogin"/>)</summary>
    [Field(3)] public uint Unknown1 { get; set; }

    /// <summary>The random key of that pair</summary>
    [Field(4)] public uint Unknown2 { get; set; }
}
