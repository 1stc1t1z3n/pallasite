using System.Buffers;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Quest;

/// <summary>
/// The things a quest asks for, for the quest panel of our client (QM-12). A packet of this server: the original client has no struct for it, and never
/// gets it (it is sent only to a connection that sent <see cref="QuestStepsAsk"/>). After the header (1): the size of the whole packet (2), the index of
/// the quest (2, the same as in <see cref="QuestInfo"/>), the count (1, 0 to 6) and for each step its kind (1), how many are done (2), how many are
/// asked (2, 1 or more) and its text (33, zero filled). Always every step of the quest; the end of the quest is the end of its <see cref="QuestInfo"/>.
/// </summary>
[Packet(0xED, EDirection.OUTGOING)]
public class QuestSteps : IPacketSerializable
{
    public const int TextSize = 33, MaxSteps = 6, StepSize = 1 + 2 + 2 + TextSize;
    private const int Fixed = 6; // header, size, index, count

    public const byte Monster = 1, Item = 2, Person = 3, Duel = 4, Place = 5;

    public ushort Index { get; set; }
    public QuestStepEntry[] Steps { get; set; } = [];

    public static byte Header => 0xED;
    public static byte? SubHeader => null;
    public static int SubHeaderOffset => 0;
    public static bool HasStaticSize => false;
    public static bool HasSequence => false;

    public ushort GetSize() => (ushort)(Fixed + Steps.Length * StepSize);

    public void Serialize(byte[] bytes, in int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (Steps.Length > MaxSteps) throw new InvalidOperationException("quest steps: at most 6");
        bytes[offset] = Header;
        BitConverter.TryWriteBytes(bytes.AsSpan(offset + 1, 2), GetSize());
        BitConverter.TryWriteBytes(bytes.AsSpan(offset + 3, 2), Index);
        bytes[offset + 5] = (byte)Steps.Length;
        var position = offset + Fixed;
        foreach (var step in Steps)
        {
            bytes[position] = step.Kind;
            BitConverter.TryWriteBytes(bytes.AsSpan(position + 1, 2), step.Done);
            BitConverter.TryWriteBytes(bytes.AsSpan(position + 3, 2), step.Total);
            bytes.WriteString(step.Text, position + 5, TextSize);
            position += StepSize;
        }
    }

    private static QuestSteps Parse(ReadOnlySpan<byte> body)
    {
        if (body.Length < Fixed - 3) throw new InvalidDataException("quest steps: too short");
        var count = body[2];
        if (count > MaxSteps || body.Length != 3 + count * StepSize) throw new InvalidDataException("quest steps: bad count");
        var steps = new QuestStepEntry[count];
        for (var i = 0; i < count; i++)
        {
            var step = body.Slice(3 + i * StepSize, StepSize);
            steps[i] = new QuestStepEntry(step[0], BitConverter.ToUInt16(step.Slice(1, 2)), BitConverter.ToUInt16(step.Slice(3, 2)), step[5..].ReadNullTerminatedString());
        }

        return new QuestSteps { Index = BitConverter.ToUInt16(body[..2]), Steps = steps };
    }

    public static QuestSteps Deserialize(ReadOnlySpan<byte> bytes, in int offset = 0)
    {
        var size = BitConverter.ToUInt16(bytes.Slice(offset, 2));
        if (size < Fixed || size - 3 > bytes.Length - offset - 2) throw new InvalidDataException("quest steps: bad size");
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
            if (size < Fixed || size > NetworkingConstants.BufferSize) throw new InvalidDataException("quest steps: size does not fit in a packet");
            return Parse(await stream.ReadByteArrayFromStreamAsync(buffer, size - 3));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

/// <summary>One thing a quest asks for: the kind (<see cref="QuestSteps.Monster"/> and the others), how many are done, how many are asked, and its text</summary>
public readonly record struct QuestStepEntry(byte Kind, ushort Done, ushort Total, string Text);
