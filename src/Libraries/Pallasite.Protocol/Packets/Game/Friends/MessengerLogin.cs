using Pallasite.Networking;

namespace Pallasite.API.Packets.Friends;

/// <summary>
/// Matches TPacketGCMessenger (GC 74), sub header 1. After the 4 bytes: name length (1) and the name. A friend came online.
/// </summary>
[Packet(0x4A, EDirection.OUTGOING)]
[SubPacket(0x01, 1)]
public class MessengerLogin : IPacketSerializable
{
    /// <summary>The name of the friend (24 characters at most)</summary>
    public string Name { get; set; } = "";

    public static byte Header => MessengerWire.Header;
    public static byte? SubHeader => 0x01;
    public static int SubHeaderOffset => 2;
    public static bool HasStaticSize => false;
    public static bool HasSequence => false;

    public ushort GetSize() => (ushort)(4 + MessengerWire.NameSize(Name));

    public void Serialize(byte[] bytes, in int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        MessengerWire.Prepare(bytes, offset, GetSize(), 0x01);
        MessengerWire.WriteName(bytes, offset + 4, Name);
    }

    public static MessengerLogin Deserialize(ReadOnlySpan<byte> bytes, in int offset = 0)
    {
        var body = MessengerWire.Body(bytes, offset);
        var position = 0;
        return new MessengerLogin { Name = MessengerWire.ReadName(body, ref position) };
    }

    public static T Deserialize<T>(ReadOnlySpan<byte> bytes, in int offset = 0)
        where T : IPacketSerializable => (T)(object)Deserialize(bytes, offset);

    public static async ValueTask<object> DeserializeFromStreamAsync(Stream stream)
    {
        var body = await MessengerWire.ReadBodyAsync(stream);
        var position = 0;
        return new MessengerLogin { Name = MessengerWire.ReadName(body, ref position) };
    }
}
