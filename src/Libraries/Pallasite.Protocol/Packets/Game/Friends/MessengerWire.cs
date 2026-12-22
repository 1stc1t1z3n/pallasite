using System.Buffers;
using System.Text;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Friends;

/// <summary>
/// The wire of TPacketGCMessenger (GC 74): header (1), size (2, the whole packet), sub header (1), then what the sub
/// header says. Names are sent as a length byte and that many bytes, with no terminator; the client keeps 24 characters at most.
/// </summary>
internal static class MessengerWire
{
    public const byte Header = 0x4A;
    public const int NameMaxLength = 24;

    /// <summary>Bytes of a name: its length byte and its characters</summary>
    public static int NameSize(string name) => 1 + Math.Min(name.Length, NameMaxLength);

    public static void Prepare(byte[] bytes, int offset, int size, byte subHeader)
    {
        bytes[offset] = Header;
        bytes[offset + 1] = (byte)size;
        bytes[offset + 2] = (byte)(size >> 8);
        bytes[offset + 3] = subHeader;
    }

    public static int WriteName(byte[] bytes, int position, string name)
    {
        var length = Math.Min(name.Length, NameMaxLength);
        bytes[position] = (byte)length;
        Encoding.ASCII.GetBytes(name.AsSpan(0, length), bytes.AsSpan(position + 1, length));
        return position + 1 + length;
    }

    public static string ReadName(ReadOnlySpan<byte> bytes, ref int position)
    {
        if (position >= bytes.Length) throw new InvalidDataException("messenger: name without a length");
        int length = bytes[position];
        if (length > NameMaxLength || position + 1 + length > bytes.Length)
            throw new InvalidDataException("messenger: name does not fit");
        var name = Encoding.ASCII.GetString(bytes.Slice(position + 1, length));
        position += 1 + length;
        return name;
    }

    /// <summary>The bytes after the size field (the sub header is already taken by the reader)</summary>
    public static async ValueTask<byte[]> ReadBodyAsync(Stream stream)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(NetworkingConstants.BufferSize);
        try
        {
            var size = await stream.ReadValueFromStreamAsync<ushort>(buffer);
            if (size < 4 || size > NetworkingConstants.BufferSize)
                throw new InvalidDataException("messenger: size does not fit in a packet");
            return size == 4 ? [] : await stream.ReadByteArrayFromStreamAsync(buffer, size - 4);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>The bytes after the size field of a packet in memory (the sub header is not in it either)</summary>
    public static ReadOnlySpan<byte> Body(ReadOnlySpan<byte> bytes, int offset)
    {
        var size = BitConverter.ToUInt16(bytes.Slice(offset, 2));
        if (size < 4 || size - 4 > bytes.Length - offset - 2) throw new InvalidDataException("messenger: bad size");
        return bytes.Slice(offset + 2, size - 4);
    }
}
