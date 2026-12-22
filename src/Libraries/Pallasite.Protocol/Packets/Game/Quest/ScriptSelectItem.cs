using Pallasite.Networking;

namespace Pallasite.API.Packets.Quest;

/// <summary>
/// Matches TPacketCGScriptSelectItem (CG 114). 6 bytes with the sequence byte: the selection (4), the item slot the
/// player picked in a quest's item selection.
/// </summary>
[Packet(0x72, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class ScriptSelectItem
{
    [Field(0)] public uint Selection { get; set; }
}
