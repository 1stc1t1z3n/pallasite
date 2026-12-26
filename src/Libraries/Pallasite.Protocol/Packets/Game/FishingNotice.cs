using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>What a fishing notice says (the sub header of <see cref="FishingNotice"/>)</summary>
public enum FishingEvent : byte
{
    /// <summary>The cast: the character throws the line; <see cref="FishingNotice.Direction"/> is the rotation in steps of 5 degrees</summary>
    Start = 0,

    /// <summary>The line is pulled in with nothing</summary>
    Stop = 1,

    /// <summary>The float moves: the fish bites (the character shows an emoticon)</summary>
    React = 2,

    /// <summary>The character holds up a catch</summary>
    Success = 3,

    /// <summary>The fish got away</summary>
    Fail = 4,

    /// <summary>For the one who fishes: the item number of what he caught or what bites; 0 is a bite of something unknown</summary>
    Fish = 5,
}

/// <summary>
/// TPacketGCFishing (GC 89), 7 bytes, packed: header, sub header, info (4), direction (1). For every sub header but <see cref="FishingEvent.Fish"/>
/// the info is the vid of the character who fishes; for <see cref="FishingEvent.Fish"/> it is an item number.
/// </summary>
[Packet(0x59, EDirection.OUTGOING)]
[PacketGenerator]
public partial class FishingNotice
{
    [Field(0)] public FishingEvent Event { get; set; }
    [Field(1)] public uint Info { get; set; }
    [Field(2)] public byte Direction { get; set; }
}
