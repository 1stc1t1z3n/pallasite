using Pallasite.Networking;

namespace Pallasite.API.Packets.Quest;

/// <summary>
/// The text the player typed in a quest's text box ([INPUT]): the original's TPacketCGQuestInputString
/// (HEADER_CG_QUEST_INPUT_STRING 30, the text, 64 + 1 bytes), with the sequence byte
/// </summary>
[Packet(0x1E, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class QuestInputString
{
    [Field(0, Length = 65)] public string Message { get; set; } = "";
}
