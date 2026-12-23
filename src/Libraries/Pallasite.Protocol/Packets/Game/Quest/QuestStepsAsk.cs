using Pallasite.Networking;

namespace Pallasite.API.Packets.Quest;

/// <summary>
/// Our client asks, once after entering the game, for <see cref="QuestSteps"/>: the server then sends the state of every running quest and each change
/// later. A packet of this server: the original client has no struct for it, and never sends it. 2 bytes with the sequence byte.
/// </summary>
[Packet(0xED, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class QuestStepsAsk
{
}
