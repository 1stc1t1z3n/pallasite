using System.Buffers;
using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// The one frame of our client's notices (duels, the skill path, the arena, the dungeon), so that a new notice costs a kind and not a header.
/// A packet of this server: the original client has no struct for it and never gets it (it is sent only to a connection that sent
/// <see cref="Quest.QuestStepsAsk"/>). After the header (1): the size of the whole packet (2), the kind (1) and the payload of that kind. A client
/// that does not know a kind skips to the size.
/// <para>
/// <b>Rules.</b> (1) The payload of a kind grows only at its end: a client reads what it knows and passes over the rest up to the size.
/// (2) A notice carries ids and numbers, never sentences: the texts are the client's. (3) A list comes in pages (<c>page, pages</c> first, several
/// frames); no frame is above <see cref="MaxSize"/> bytes, and <see cref="Create"/> checks it where a notice is built. (4) One ask
/// (<see cref="Quest.QuestStepsAsk"/>) opens every kind. (5) A kind sent often writes into a buffer that is used again, not a new array.
/// </para>
/// </summary>
[Packet(0xEF, EDirection.OUTGOING)]
public class Notice : IPacketSerializable
{
    /// <summary>The kinds; 5 and up are free</summary>
    public const byte KindDuel = 1, KindSkillPathOpen = 2, KindArenaState = 3, KindDungeonState = 4, KindPartyPlaces = 5;

    private const int Fixed = 4; // header, size, kind
    public const int MaxSize = 512;

    /// <summary>A notice of <paramref name="kind"/>; refused here, where it is built, when the frame would pass <see cref="MaxSize"/></summary>
    public static Notice Create(byte kind, byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (Fixed + payload.Length > MaxSize) throw new ArgumentException($"notice: {Fixed + payload.Length} bytes, the most is {MaxSize}", nameof(payload));
        return new Notice { Kind = kind, Payload = payload };
    }

    /// <summary>The duel kind: <c>event</c> (1), the other player's vid (4), his name (25), his level (2), his race (1), the seconds left (1) and the reason (1)</summary>
    public const int DuelPayloadSize = 35, NameSize = 25;

    /// <summary>The dungeon kind: in (1), id (33), floor (1)</summary>
    public const int DungeonPayloadSize = 35, DungeonIdSize = 33;

    public const byte AskedYou = 1, YouAsked = 2, Ended = 3, Denied = 4, BlockState = 5;

    public byte Kind { get; set; }
    public IReadOnlyList<byte> Payload { get; set; } = [];

    public static byte Header => 0xEF;
    public static byte? SubHeader => null;
    public static int SubHeaderOffset => 0;
    public static bool HasStaticSize => false;
    public static bool HasSequence => false;

    public ushort GetSize() => (ushort)(Fixed + Payload.Count);

    /// <summary>The skill path kind (B2-38): the server opens the window of the path; no payload</summary>
    public static Notice SkillPathOpen() => Create(KindSkillPathOpen, []);

    /// <summary>The duel kind (B2-37): what happened to a challenge, told to one of its two players</summary>
    public static Notice Duel(byte duelEvent, uint vid, string name, ushort level, byte race, byte seconds, byte reason)
    {
        ArgumentNullException.ThrowIfNull(name);
        var payload = new byte[DuelPayloadSize];
        payload[0] = duelEvent;
        BitConverter.TryWriteBytes(payload.AsSpan(1, 4), vid);
        payload.WriteString(name, 5, NameSize);
        BitConverter.TryWriteBytes(payload.AsSpan(30, 2), level);
        payload[32] = race;
        payload[33] = seconds;
        payload[34] = reason;
        return Create(KindDuel, payload);
    }

    /// <summary>The arena kind (B2-38): state 0 out, 1 queued, 2 called, 3 in the match, 4 result known; mode 1 or 2; seconds (waited, or left to answer); two opponents (race 1, level 2; 0 when none); the round, rounds won by us and by them, and how many there are</summary>
    public const int ArenaPayloadSize = 14;

    public static Notice Arena(byte state, byte mode, ushort seconds, (byte Race, ushort Level) first, (byte Race, ushort Level) second,
        byte round, byte wonByUs, byte wonByThem, byte rounds)
    {
        var payload = new byte[ArenaPayloadSize];
        payload[0] = state;
        payload[1] = mode;
        BitConverter.TryWriteBytes(payload.AsSpan(2, 2), seconds);
        payload[4] = first.Race;
        BitConverter.TryWriteBytes(payload.AsSpan(5, 2), first.Level);
        payload[7] = second.Race;
        BitConverter.TryWriteBytes(payload.AsSpan(8, 2), second.Level);
        (payload[10], payload[11], payload[12], payload[13]) = (round, wonByUs, wonByThem, rounds);
        return Create(KindArenaState, payload);
    }

    /// <summary>The party places kind (B2-39): count 1, then for each member id 4, x 4 and y 4 (world units, little endian); at most 8 members</summary>
    public const int PartyPlaceSize = 12, PartyPlacesMax = 8;

    /// <summary>A notice of kind 5 over a payload of <see cref="PartyPlacesBuffer"/></summary>
    public static Notice PartyPlaces(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return Create(KindPartyPlaces, payload);
    }

    /// <summary>The payload of <paramref name="count"/> members, to be filled with <see cref="SetPartyPlace"/></summary>
    public static byte[] PartyPlacesBuffer(int count)
    {
        var p = new byte[1 + count * PartyPlaceSize];
        p[0] = (byte)count;
        return p;
    }

    public static void SetPartyPlace(byte[] payload, int index, uint id, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var at = 1 + index * PartyPlaceSize;
        BitConverter.TryWriteBytes(payload.AsSpan(at, 4), id);
        BitConverter.TryWriteBytes(payload.AsSpan(at + 4, 4), x);
        BitConverter.TryWriteBytes(payload.AsSpan(at + 8, 4), y);
    }

    /// <summary>The dungeon kind (B2-38): <c>in</c> (1, 0 or 1), the id of the dungeon (33, empty when out) and the floor (1, from 1; 0 when out)</summary>
    public static Notice Dungeon(bool inside, string id, int floor)
    {
        ArgumentNullException.ThrowIfNull(id);
        var payload = new byte[DungeonPayloadSize];
        payload[0] = inside ? (byte)1 : (byte)0;
        payload.WriteString(id, 1, DungeonIdSize);
        payload[34] = (byte)Math.Clamp(floor, 0, byte.MaxValue);
        return Create(KindDungeonState, payload);
    }

    public void Serialize(byte[] bytes, in int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (GetSize() > MaxSize) throw new InvalidOperationException("notice: too long");
        bytes[offset] = Header;
        BitConverter.TryWriteBytes(bytes.AsSpan(offset + 1, 2), GetSize());
        bytes[offset + 3] = Kind;
        for (var i = 0; i < Payload.Count; i++) bytes[offset + Fixed + i] = Payload[i];
    }

    private static Notice Parse(ReadOnlySpan<byte> body) => new() { Kind = body[0], Payload = body[1..].ToArray() };

    public static Notice Deserialize(ReadOnlySpan<byte> bytes, in int offset = 0)
    {
        var size = BitConverter.ToUInt16(bytes.Slice(offset, 2));
        if (size < Fixed || size > MaxSize || size - 3 > bytes.Length - offset - 2) throw new InvalidDataException("notice: bad size");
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
            if (size < Fixed || size > MaxSize) throw new InvalidDataException("notice: size does not fit");
            return Parse(await stream.ReadByteArrayFromStreamAsync(buffer, size - 3));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
