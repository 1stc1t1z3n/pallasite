using System.Buffers;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Quest;

/// <summary>
/// Matches TPacketGCQuestInfo (GC 81): the line of a quest in the client's quest page. After the header (1), the size of the whole
/// packet (2), the index of the quest (2) and a flag byte saying which blocks follow, in this order and only the ones whose bit is on:
/// begin or end (1: 1 creates the line, 0 deletes it), title (31), clock name (17), clock value (4, seconds), counter name (17),
/// counter value (4) and icon file (25). The bits are those blocks in that order (1, 2, 4, 8, 16, 32, 64). Without the begin or end
/// block it updates the line that is there. The strings are zero filled in the client's code page.
/// </summary>
[Packet(0x51, EDirection.OUTGOING)]
public class QuestInfo : IPacketSerializable
{
    public const int TitleSize = 31, ClockNameSize = 17, CounterNameSize = 17, IconSize = 25;
    private const int Fixed = 6; // header, size, index, flags

    /// <summary>The quest's number for the client: the line is found by it (the client keeps 2 bytes)</summary>
    public ushort Index { get; set; }

    /// <summary>True creates the line, false deletes it, null is an update</summary>
    public bool? Begin { get; set; }

    public string? Title { get; set; }
    public string? ClockName { get; set; }
    public int? ClockValue { get; set; }
    public string? CounterName { get; set; }
    public int? CounterValue { get; set; }
    public string? Icon { get; set; }

    public static byte Header => 0x51;
    public static byte? SubHeader => null;
    public static int SubHeaderOffset => 0;
    public static bool HasStaticSize => false;
    public static bool HasSequence => false;

    private byte Flags => (byte)((Begin is null ? 0 : 1) | (Title is null ? 0 : 2) | (ClockName is null ? 0 : 4) |
                                 (ClockValue is null ? 0 : 8) | (CounterName is null ? 0 : 16) | (CounterValue is null ? 0 : 32) |
                                 (Icon is null ? 0 : 64));

    public ushort GetSize() => (ushort)(Fixed + (Begin is null ? 0 : 1) + (Title is null ? 0 : TitleSize) +
                                         (ClockName is null ? 0 : ClockNameSize) + (ClockValue is null ? 0 : 4) +
                                         (CounterName is null ? 0 : CounterNameSize) + (CounterValue is null ? 0 : 4) +
                                         (Icon is null ? 0 : IconSize));

    public void Serialize(byte[] bytes, in int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var size = GetSize();
        bytes[offset] = Header;
        BitConverter.TryWriteBytes(bytes.AsSpan(offset + 1, 2), size);
        BitConverter.TryWriteBytes(bytes.AsSpan(offset + 3, 2), Index);
        bytes[offset + 5] = Flags;
        var position = offset + Fixed;
        if (Begin is { } begin) bytes[position++] = begin ? (byte)1 : (byte)0;
        position = Text(bytes, position, Title, TitleSize);
        position = Text(bytes, position, ClockName, ClockNameSize);
        position = Number(bytes, position, ClockValue);
        position = Text(bytes, position, CounterName, CounterNameSize);
        position = Number(bytes, position, CounterValue);
        Text(bytes, position, Icon, IconSize);
    }

    private static int Text(byte[] bytes, int position, string? text, int size)
    {
        if (text is null) return position;
        bytes.WriteString(text, position, size);
        return position + size;
    }

    private static int Number(byte[] bytes, int position, int? value)
    {
        if (value is null) return position;
        BitConverter.TryWriteBytes(bytes.AsSpan(position, 4), value.Value);
        return position + 4;
    }

    /// <summary>Reads the packet after its header and size, whose bytes are <paramref name="body"/> (index, flags and the blocks)</summary>
    private static QuestInfo Parse(ReadOnlySpan<byte> body)
    {
        if (body.Length < Fixed - 3) throw new InvalidDataException("quest info: too short");
        var info = new QuestInfo { Index = BitConverter.ToUInt16(body[..2]) };
        var flags = body[2];
        var position = 3;
        if ((flags & 1) != 0) info.Begin = Take(body, ref position, 1)[0] != 0;
        if ((flags & 2) != 0) info.Title = Take(body, ref position, TitleSize).ReadNullTerminatedString();
        if ((flags & 4) != 0) info.ClockName = Take(body, ref position, ClockNameSize).ReadNullTerminatedString();
        if ((flags & 8) != 0) info.ClockValue = BitConverter.ToInt32(Take(body, ref position, 4));
        if ((flags & 16) != 0) info.CounterName = Take(body, ref position, CounterNameSize).ReadNullTerminatedString();
        if ((flags & 32) != 0) info.CounterValue = BitConverter.ToInt32(Take(body, ref position, 4));
        if ((flags & 64) != 0) info.Icon = Take(body, ref position, IconSize).ReadNullTerminatedString();
        return info;
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> body, ref int position, int count)
    {
        if (position + count > body.Length) throw new InvalidDataException("quest info: a block does not fit");
        var part = body.Slice(position, count);
        position += count;
        return part;
    }

    public static QuestInfo Deserialize(ReadOnlySpan<byte> bytes, in int offset = 0)
    {
        var size = BitConverter.ToUInt16(bytes.Slice(offset, 2));
        if (size < Fixed || size - 3 > bytes.Length - offset - 2) throw new InvalidDataException("quest info: bad size");
        return Parse(bytes.Slice(offset + 2, size - 3));
    }

    public static T Deserialize<T>(ReadOnlySpan<byte> bytes, in int offset = 0)
        where T : IPacketSerializable => (T)(object)Deserialize(bytes, offset);

    public static async ValueTask<object> DeserializeFromStreamAsync(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var buffer = ArrayPool<byte>.Shared.Rent(NetworkingConstants.BufferSize);
        try
        {
            var size = await stream.ReadValueFromStreamAsync<ushort>(buffer);
            if (size < Fixed || size > NetworkingConstants.BufferSize) throw new InvalidDataException("quest info: size does not fit in a packet");
            return Parse(await stream.ReadByteArrayFromStreamAsync(buffer, size - 3));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
