using System.Buffers.Binary;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// Matches TPacketCGGuildSymbolUpload (CG 112). Header (1), size (2, the whole packet: 7 + the image), guild id (4), then the emblem's
/// image. Sent WITHOUT the sequence byte, on the guild mark connection. Written by hand: it is larger than the read buffer that the generated
/// packets are held to, so it has a limit of its own, <see cref="MaxImage"/>
/// </summary>
[Packet(0x70, EDirection.INCOMING)]
public class GuildSymbolUpload : IPacketSerializable, ISensitivePacket // not sensitive: kept out of the debug log for its size
{
    /// <summary>The largest emblem (our choice)</summary>
    public const int MaxImage = 32 * 1024;

    private const int Head = 7;

    public ushort Size => GetSize();

    /// <summary>The guild's number</summary>
    public uint Handle { get; set; }

    public byte[] Data { get; set; } = [];

    public static byte Header => 0x70;
    public static byte? SubHeader => null;
    public static int SubHeaderOffset => 0;
    public static bool HasStaticSize => false;
    public static bool HasSequence => false;

    public ushort GetSize() => checked((ushort)(Head + Data.Length));

    public void Serialize(byte[] bytes, in int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        bytes[offset] = Header;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 1), GetSize());
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset + 3), Handle);
        Data.CopyTo(bytes, offset + Head);
    }

    /// <summary>How many bytes of image follow the guild's number</summary>
    private static int ImageLength(ushort size, int most) => size >= Head && size - Head <= most
        ? size - Head
        : throw new InvalidDataException("guild emblem: bad size");

    public static GuildSymbolUpload Deserialize(ReadOnlySpan<byte> bytes, in int offset = 0)
    {
        var length = ImageLength(BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]), MaxImage);
        return new GuildSymbolUpload
        {
            Handle = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(offset + 2)..]),
            Data = bytes.Slice(offset + 6, length).ToArray()
        };
    }

    public static T Deserialize<T>(ReadOnlySpan<byte> bytes, in int offset = 0)
        where T : IPacketSerializable => (T)(object)Deserialize(bytes, offset);

    public static async ValueTask<object> DeserializeFromStreamAsync(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var head = new byte[Head - 1];
        await stream.ReadExactlyAsync(head);
        // larger than the read buffer only where the connection may send it: refused before anything is allocated for it
        var most = stream is ILargePacketStream { MayReadLargePackets: true } ? MaxImage : NetworkingConstants.BufferSize;
        var data = new byte[ImageLength(BinaryPrimitives.ReadUInt16LittleEndian(head), most)];
        await stream.ReadExactlyAsync(data);
        return new GuildSymbolUpload { Handle = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(2)), Data = data };
    }
}
