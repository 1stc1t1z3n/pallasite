using Pallasite.Networking;

namespace Pallasite.API.Packets.Finder;

/// <summary>
/// Party finder: the dungeons and bosses a party may look for. A packet of this server: the original client has no struct for it (no TPacketGC...
/// matches), and never gets it. Header (1), size (2, the whole packet), request (4), part (1), parts (1), then 61 byte entries, 60 a packet.
/// </summary>
[Packet(0xE9, EDirection.OUTGOING)]
[PacketGenerator]
public partial class PartyFinderTargets
{
    public const int MaxEntries = 60;

    [Field(0)] public ushort Size => (ushort)(9 + 61 * Entries.Length);
    [Field(1)] public uint Request { get; set; }
    /// <summary>0 to <see cref="Parts"/> - 1</summary>
    [Field(2)] public byte Part { get; set; }
    [Field(3)] public byte Parts { get; set; }
    [Field(4)] public FinderTargetEntry[] Entries { get; set; } = [];
}

/// <summary>An entry of <see cref="PartyFinderTargets"/>, 61 bytes. <see cref="Kind"/>: 1 a dungeon, 2 a boss; a kind a client does not know is shown with the others</summary>
public class FinderTargetEntry
{
    [Field(0)] public ushort Number { get; set; }
    [Field(1)] public byte Kind { get; set; }

    /// <summary>The id of the dungeon, or the name of the map</summary>
    [Field(2, Length = 33)] public string Id { get; set; } = "";

    /// <summary>The monster of a boss, 0 for a dungeon</summary>
    [Field(3)] public uint Monster { get; set; }

    /// <summary>0 until a dungeon has more than one; equal ids are one entry in the window</summary>
    [Field(4)] public byte Difficulty { get; set; }
    [Field(5)] public byte MinLevel { get; set; }
    [Field(6)] public byte MaxLevel { get; set; }
    [Field(7)] public byte MinPlayers { get; set; }
    [Field(8)] public byte MaxPlayers { get; set; }

    /// <summary>Seconds the monster comes back after, the least and the most; 0: does not apply</summary>
    [Field(9)] public uint ComesBackMin { get; set; }
    [Field(10)] public uint ComesBackMax { get; set; }
    [Field(11)] public byte Parties { get; set; }

    /// <summary>The version of the drops: 0 for now</summary>
    [Field(12)] public uint DropsVersion { get; set; }

    /// <summary>0 open to who asks, 1 too low, 2 below him, 3 not yet</summary>
    [Field(13)] public byte State { get; set; }

    /// <summary>Seconds until he may enter, when <see cref="State"/> is 3</summary>
    [Field(14)] public ushort MayEnterIn { get; set; }
}
