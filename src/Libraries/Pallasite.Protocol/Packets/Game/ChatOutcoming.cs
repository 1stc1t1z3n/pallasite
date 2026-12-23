using Pallasite.API.Game.Types;
using Pallasite.Networking;

namespace Pallasite.API.Packets;

[Packet(0x04, EDirection.OUTGOING, Sequence = false)]
[PacketGenerator]
public partial class ChatOutcoming
{
    /// <summary>The most characters that a line the server writes on its own (an announcement of a dungeon) may have: the chat buffer of the client takes it whole</summary>
    public const int MaxMessageLength = 200;

    [Field(0)] public ushort Size => (ushort)Message.Length;

    [Field(1)] public ChatMessageType MessageType { get; set; }

    [Field(2)] public uint Vid { get; set; }

    [Field(3)] public EEmpire Empire { get; set; }

    public string Message { get; set; } = "";

    public override string ToString()
    {
        return base.ToString() + $" {Message}";
    }
}
