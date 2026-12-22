using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

[Packet(0x50, EDirection.INCOMING)]
[SubPacket(0x05, 0)]
public partial class GuildNewsAddPacket
{
    [Field(0)] public byte Size => (byte)Message.Length;
    [Field(1)] public string Message { get; set; } = "";
}

// workaround because the packet serializer currently does not support GetSize with 2byte size or bigger
[SuppressMessage("ReSharper", "ArrangeThisQualifier")]
#pragma warning disable CA1062 // validate parameters
public partial class GuildNewsAddPacket : IPacketSerializable
{
    public static byte Header => 0x50;
    public static byte? SubHeader => 0x05;
    public static int SubHeaderOffset => 0;
    public static bool HasStaticSize => false;
    public static bool HasSequence => true;

    /// <summary>
    /// TPacketCGGuild, sub header 5 (add news): header, sub header, the length of the text (1), the text and its null
    /// terminator, then the sequence byte every client packet ends with. The length counts bytes (one per character, as
    /// the client writes the Windows-1252 text), not the packet; the reader below takes <c>length + 1</c> bytes.
    /// </summary>
    public void Serialize(byte[] bytes, in int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var length = TextLength();
        bytes[offset + 0] = 0x50;
        bytes[offset + 1] = 0x05;
        bytes[offset + 2] = (byte)length;
        bytes.WriteString(this.Message, offset + 3, length + 1);
        bytes[offset + 3 + length + 1] = 0; // the sequence byte, as the generated client packets
    }

    /// <summary>The whole packet: header, sub header, length, the text with its terminator, the sequence byte</summary>
    public ushort GetSize()
    {
        return (ushort)(3 + TextLength() + 1 + 1);
    }

    // one byte per character: the length field is one byte, so a longer text cannot be written
    private int TextLength()
    {
        var length = this.Message?.Length ?? 0;
        return length <= byte.MaxValue
            ? length
            : throw new InvalidOperationException($"A guild news text has at most {byte.MaxValue} characters on the wire, not {length}");
    }

    public static GuildNewsAddPacket Deserialize(ReadOnlySpan<byte> bytes, in int offset = 0)
    {
        var size = bytes[(offset + 0)] + 1;
        var message = (bytes[(offset + 1)..(offset + 1 + size)]).ReadNullTerminatedString();
        var obj = new GuildNewsAddPacket { Message = message };
        return obj;
    }

    public static T Deserialize<T>(ReadOnlySpan<byte> bytes, in int offset = 0)
        where T : IPacketSerializable
    {
        return (T)(object)Deserialize(bytes, offset);
    }

    public static async ValueTask<object> DeserializeFromStreamAsync(Stream stream)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(NetworkingConstants.BufferSize);
        try
        {
            var size = await stream.ReadValueFromStreamAsync<Byte>(buffer) + 1;
            var message = await stream.ReadStringFromStreamAsync(buffer, size);
            var obj = new GuildNewsAddPacket { Message = message };
            return obj;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}