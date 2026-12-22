using Pallasite.Networking;

namespace Pallasite.API.Packets.Quest;

/// <summary>
/// Matches TPacketCGQuestConfirm (CG 31). 7 bytes with the sequence byte: answer (1, yes or no), request pid (4).
/// The answer to a confirmation window the server opened.
/// </summary>
[Packet(0x1F, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class QuestConfirmAnswer
{
    [Field(0)] public byte Answer { get; set; }
    [Field(1)] public uint RequestPid { get; set; }
}
