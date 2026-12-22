using Pallasite.Networking;

namespace Pallasite.API.Packets.Friends;

/// <summary>
/// Matches TPacketGCMessenger (GC 74), sub header 0. After the 4 bytes, for each friend: state (1), name length (1) and the
/// name (<see cref="MessengerFriend"/>). The client reads entries until the size is used up; an empty list is the 4 bytes alone.
/// </summary>
[Packet(0x4A, EDirection.OUTGOING)]
[SubPacket(0x00, 1)]
public class MessengerList : IPacketSerializable
{
    public MessengerFriend[] Friends { get; set; } = [];

    public static byte Header => MessengerWire.Header;
    public static byte? SubHeader => 0x00;
    public static int SubHeaderOffset => 2;
    public static bool HasStaticSize => false;
    public static bool HasSequence => false;

    public ushort GetSize()
    {
        var size = 4;
        foreach (var friend in Friends) size += 1 + MessengerWire.NameSize(friend.Name);
        return (ushort)size;
    }

    public void Serialize(byte[] bytes, in int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        MessengerWire.Prepare(bytes, offset, GetSize(), 0x00);
        var position = offset + 4;
        foreach (var friend in Friends)
        {
            bytes[position++] = (byte)friend.State;
            position = MessengerWire.WriteName(bytes, position, friend.Name);
        }
    }

    private static MessengerList Parse(ReadOnlySpan<byte> body)
    {
        var friends = new List<MessengerFriend>();
        var position = 0;
        while (position < body.Length)
        {
            var state = (MessengerState)body[position++];
            friends.Add(new MessengerFriend { State = state, Name = MessengerWire.ReadName(body, ref position) });
        }

        return new MessengerList { Friends = [.. friends] };
    }

    public static MessengerList Deserialize(ReadOnlySpan<byte> bytes, in int offset = 0) =>
        Parse(MessengerWire.Body(bytes, offset));

    public static T Deserialize<T>(ReadOnlySpan<byte> bytes, in int offset = 0)
        where T : IPacketSerializable => (T)(object)Deserialize(bytes, offset);

    public static async ValueTask<object> DeserializeFromStreamAsync(Stream stream) =>
        Parse(await MessengerWire.ReadBodyAsync(stream));
}

/// <summary>One friend of <see cref="MessengerList"/></summary>
public class MessengerFriend
{
    public MessengerState State { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>MESSENGER_CONNECTED_STATE_*: a bit mask on the client (2 is the mobile flag, not used here)</summary>
[Flags]
public enum MessengerState : byte
{
    None = 0,
    Online = 1,
    Mobile = 2
}
