using System.Buffers;
using System.Text;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Quest;

/// <summary>
/// The page of the quest window of our client (docs/design/client/client-packets.md, B2-36 section 3). A packet of this server: the original client has no struct for
/// it and never gets it (only a connection that sent <see cref="QuestStepsAsk"/> does). After the header (1): the size of the whole packet (2), the quest index
/// (2, as in <see cref="QuestInfo"/>), the state (1: 0 offered, 1 running, 2 ready), the page (1) and the pages (1), the quest id (33), the level asked (2, 0 none),
/// the title (33) and the speaker (33), the body (2 + n bytes of UTF-8 with the tokens of the marks), the steps (1 + 71 each, at most 6), the experience (4) and the
/// yang (4), whether the player chooses one of the items (1), and the items (1 + 9 each, at most 6). Texts are UTF-8, zero filled, cut on the boundary of a character.
/// </summary>
[Packet(0xEE, EDirection.OUTGOING)]
public class QuestPage : IPacketSerializable
{
    public const int TextSize = 33, MaxSteps = 6, MaxItems = 6, StepSize = 1 + 2 + 2 + TextSize + TextSize, ItemSize = 4 + 2 + 1 + 1 + 1;

    /// <summary>The body is at most this many bytes: a page is a page, not a book</summary>
    public const int MaxBody = 1200;

    private const int Head = 1 + 2 + 2 + 1 + 1 + 1 + TextSize + 2 + TextSize + TextSize + 2; // up to the body bytes

    public const byte Offered = 0, Running = 1, Ready = 2;

    public ushort Index { get; set; }
    public byte State { get; set; }
    public byte Page { get; set; }
    public byte Pages { get; set; }
    public string QuestId { get; set; } = "";
    public ushort Level { get; set; }
    public string Title { get; set; } = "";
    public string Speaker { get; set; } = "";
    public byte[] Body { get; set; } = [];
    public QuestPageStep[] Steps { get; set; } = [];
    public uint Experience { get; set; }
    public uint Yang { get; set; }
    public bool Choose { get; set; }
    public QuestPageItem[] Items { get; set; } = [];

    public static byte Header => 0xEE;
    public static byte? SubHeader => null;
    public static int SubHeaderOffset => 0;
    public static bool HasStaticSize => false;
    public static bool HasSequence => false;

    public ushort GetSize() => (ushort)(Head + Body.Length + 1 + Steps.Length * StepSize + 4 + 4 + 1 + 1 + Items.Length * ItemSize);

    /// <summary>The text in a field of <paramref name="size"/> bytes: UTF-8 cut on the boundary of a character, the last byte a zero</summary>
    private static void WriteText(Span<byte> field, string? text)
    {
        field.Clear();
        if (string.IsNullOrEmpty(text)) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        var end = Math.Min(bytes.Length, field.Length - 1);
        while (end > 0 && end < bytes.Length && (bytes[end] & 0xC0) == 0x80) end--;
        bytes.AsSpan(0, end).CopyTo(field);
    }

    private static string ReadText(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? field : field[..end]);
    }

    public void Serialize(byte[] bytes, in int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (Steps.Length > MaxSteps) throw new InvalidOperationException("quest page: at most 6 steps");
        if (Items.Length > MaxItems) throw new InvalidOperationException("quest page: at most 6 items");
        if (Body.Length > MaxBody) throw new InvalidOperationException("quest page: the body is too long");
        var p = offset;
        bytes[p++] = Header;
        BitConverter.TryWriteBytes(bytes.AsSpan(p, 2), GetSize());
        p += 2;
        BitConverter.TryWriteBytes(bytes.AsSpan(p, 2), Index);
        p += 2;
        bytes[p++] = State;
        bytes[p++] = Page;
        bytes[p++] = Pages;
        WriteText(bytes.AsSpan(p, TextSize), QuestId);
        p += TextSize;
        BitConverter.TryWriteBytes(bytes.AsSpan(p, 2), Level);
        p += 2;
        WriteText(bytes.AsSpan(p, TextSize), Title);
        p += TextSize;
        WriteText(bytes.AsSpan(p, TextSize), Speaker);
        p += TextSize;
        BitConverter.TryWriteBytes(bytes.AsSpan(p, 2), (ushort)Body.Length);
        p += 2;
        Body.CopyTo(bytes, p);
        p += Body.Length;
        bytes[p++] = (byte)Steps.Length;
        foreach (var step in Steps)
        {
            bytes[p] = step.Kind;
            BitConverter.TryWriteBytes(bytes.AsSpan(p + 1, 2), step.Done);
            BitConverter.TryWriteBytes(bytes.AsSpan(p + 3, 2), step.Total);
            WriteText(bytes.AsSpan(p + 5, TextSize), step.Text);
            WriteText(bytes.AsSpan(p + 5 + TextSize, TextSize), step.Sub);
            p += StepSize;
        }

        BitConverter.TryWriteBytes(bytes.AsSpan(p, 4), Experience);
        BitConverter.TryWriteBytes(bytes.AsSpan(p + 4, 4), Yang);
        p += 8;
        bytes[p++] = Choose ? (byte)1 : (byte)0;
        bytes[p++] = (byte)Items.Length;
        foreach (var item in Items)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(p, 4), item.Vnum);
            BitConverter.TryWriteBytes(bytes.AsSpan(p + 4, 2), item.Count);
            bytes[p + 6] = item.Fits ? (byte)1 : (byte)0;
            bytes[p + 7] = item.Classes;
            bytes[p + 8] = item.Paths;
            p += ItemSize;
        }
    }

    private static QuestPage Parse(ReadOnlySpan<byte> body)
    {
        // body: what follows the size (the packet without its first three bytes)
        const int upToBody = Head - 3;
        if (body.Length < upToBody + 1 + 8 + 2) throw new InvalidDataException("quest page: too short");
        var page = new QuestPage
        {
            Index = BitConverter.ToUInt16(body[..2]),
            State = body[2],
            Page = body[3],
            Pages = body[4],
            QuestId = ReadText(body.Slice(5, TextSize)),
            Level = BitConverter.ToUInt16(body.Slice(5 + TextSize, 2)),
            Title = ReadText(body.Slice(7 + TextSize, TextSize)),
            Speaker = ReadText(body.Slice(7 + 2 * TextSize, TextSize)),
        };
        var p = 7 + 3 * TextSize;
        var length = BitConverter.ToUInt16(body.Slice(p, 2));
        p += 2;
        if (length > MaxBody || body.Length < p + length + 1) throw new InvalidDataException("quest page: bad body");
        page.Body = body.Slice(p, length).ToArray();
        p += length;
        var steps = body[p++];
        if (steps > MaxSteps || body.Length < p + steps * StepSize + 10) throw new InvalidDataException("quest page: bad steps");
        page.Steps = new QuestPageStep[steps];
        for (var i = 0; i < steps; i++)
        {
            var s = body.Slice(p, StepSize);
            page.Steps[i] = new QuestPageStep(s[0], BitConverter.ToUInt16(s.Slice(1, 2)), BitConverter.ToUInt16(s.Slice(3, 2)), ReadText(s.Slice(5, TextSize)), ReadText(s.Slice(5 + TextSize, TextSize)));
            p += StepSize;
        }

        page.Experience = BitConverter.ToUInt32(body.Slice(p, 4));
        page.Yang = BitConverter.ToUInt32(body.Slice(p + 4, 4));
        page.Choose = body[p + 8] != 0;
        var items = body[p + 9];
        p += 10;
        if (items > MaxItems || body.Length != p + items * ItemSize) throw new InvalidDataException("quest page: bad items");
        page.Items = new QuestPageItem[items];
        for (var i = 0; i < items; i++)
        {
            var s = body.Slice(p, ItemSize);
            page.Items[i] = new QuestPageItem(BitConverter.ToUInt32(s[..4]), BitConverter.ToUInt16(s.Slice(4, 2)), s[6] != 0, s[7], s[8]);
            p += ItemSize;
        }

        return page;
    }

    public static QuestPage Deserialize(ReadOnlySpan<byte> bytes, in int offset = 0)
    {
        var size = BitConverter.ToUInt16(bytes.Slice(offset, 2));
        if (size < Head || size - 3 > bytes.Length - offset - 2) throw new InvalidDataException("quest page: bad size");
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
            if (size < Head || size > NetworkingConstants.BufferSize) throw new InvalidDataException("quest page: size does not fit in a packet");
            return Parse(await stream.ReadByteArrayFromStreamAsync(buffer, size - 3));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

/// <summary>One thing the quest asks for: the kind (1 monster, 2 item, 3 person, 4 duel, 5 place), how many are done and asked, its text and its optional second line</summary>
public readonly record struct QuestPageStep(byte Kind, ushort Done, ushort Total, string Text, string Sub);

/// <summary>A prize item: the vnum and the count, whether this player's class and path may take it, and the masks of the classes and the paths it is for (0 for all)</summary>
public readonly record struct QuestPageItem(uint Vnum, ushort Count, bool Fits, byte Classes, byte Paths);
