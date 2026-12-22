using System.Text;
using AwesomeAssertions;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets.Guild;
using Xunit;

namespace Core.Tests;

/// <summary>
/// S1-73: the guild packets with an array of records (TPacketGCGuild: header, size (2), subheader (1),
/// then the records). Exact bytes as the original sends them (the list packets: members, grades,
/// comment refresh), with 0, 1 and N records, and read back as the packet reader does it (the header and
/// the subheader are not handed to the deserializer).
/// </summary>
public class GuildArrayPacketTests
{
    private static byte[] Serialize(Pallasite.Networking.IPacketSerializable packet)
    {
        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);
        return bytes;
    }

    /// <summary>What PacketReader hands to the deserializer: the size (2), then what follows the subheader</summary>
    private static byte[] Body(byte[] wire) => [.. wire[1..3], .. wire[4..]];

    private static byte[] Text(string value, int length)
    {
        var bytes = new byte[length];
        Encoding.ASCII.GetBytes(value).CopyTo(bytes, 0);
        return bytes;
    }

    private static byte[] Header(byte subHeader, int size) => [0x4B, (byte)size, (byte)(size >> 8), subHeader];

    // The member record: pid (4); grade (1), is_general (1), job (1), level (1); offer (4); name_flag (1);
    // name (25 bytes). 38 bytes.
    private static GuildMember Member(int i) => new()
    {
        PlayerId = 0x01020300u + (uint)i, Rank = (byte)(i + 1), IsGeneral = i % 2 == 0,
        Class = EPlayerClassGendered.SURA_MALE, Level = (byte)(10 + i), SpentExperience = 0x0A0B0C00u + (uint)i,
        IsNameSent = true, Name = $"Member{i}",
    };

    private static byte[] MemberBytes(GuildMember m) =>
    [
        .. BitConverter.GetBytes(m.PlayerId), m.Rank, (byte)(m.IsGeneral ? 1 : 0), (byte)m.Class, m.Level,
        .. BitConverter.GetBytes(m.SpentExperience), 1, .. Text(m.Name, 25),
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task GuildMemberList_IsTheOriginalLayout_AndReadsBackAsync(int count)
    {
        var packet = new GuildMemberPacket { Members = [.. Enumerable.Range(0, count).Select(Member)] };

        var wire = Serialize(packet);

        wire.Should().Equal([.. Header(0x02, 4 + 38 * count), .. packet.Members.SelectMany(MemberBytes)]);
        foreach (var read in new[]
                 {
                     GuildMemberPacket.Deserialize(Body(wire)),
                     (GuildMemberPacket)await GuildMemberPacket.DeserializeFromStreamAsync(new MemoryStream(Body(wire)))
                 })
        {
            read.Members.Should().BeEquivalentTo(packet.Members, o => o.WithStrictOrdering());
        }
    }

    // All the grades: count (1) (15); then per grade the grade (1), the name (9 bytes) and the auth flags (1)
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    public async Task GuildRanks_AreTheOriginalLayout_AndReadBackAsync(int count)
    {
        var packet = new GuildRankPacket
        {
            Ranks =
            [
                .. Enumerable.Range(1, count).Select(i => new GuildRankDataPacket
                {
                    Rank = (byte)i, Name = $"Rank{i}", Permissions = (GuildRankPermissions)(i % 16)
                })
            ]
        };

        var wire = Serialize(packet);

        wire.Should().Equal([
            .. Header(0x03, 5 + 11 * count), 15,
            .. packet.Ranks.SelectMany(r => (byte[])[r.Rank, .. Text(r.Name, 9), (byte)r.Permissions])
        ]);
        foreach (var read in new[]
                 {
                     GuildRankPacket.Deserialize(Body(wire)),
                     (GuildRankPacket)await GuildRankPacket.DeserializeFromStreamAsync(new MemoryStream(Body(wire)))
                 })
        {
            read.Length.Should().Be(15);
            read.Ranks.Should().BeEquivalentTo(packet.Ranks, o => o.WithStrictOrdering());
        }
    }

    // Refreshing the comments: count (1); then per comment id (4); name (25 bytes);
    // content (51 bytes). 80 bytes.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(12)]
    public async Task GuildNews_IsTheOriginalLayout_AndReadsBackAsync(int count)
    {
        var packet = new GuildNews[count];
        for (var i = 0; i < count; i++)
        {
            packet[i] = new GuildNews { NewsId = 1000u + (uint)i, PlayerName = $"Writer{i}", Message = $"Hello {i}" };
        }

        var news = new GuildNewsPacket { News = packet };
        var wire = Serialize(news);

        news.Size.Should().Be((ushort)wire.Length, "Size is the whole packet");
        wire.Should().Equal([
            .. Header(0x09, 5 + 80 * count), (byte)count,
            .. packet.SelectMany(n =>
                (byte[])[.. BitConverter.GetBytes(n.NewsId), .. Text(n.PlayerName, 25), .. Text(n.Message, 51)])
        ]);
        foreach (var read in new[]
                 {
                     GuildNewsPacket.Deserialize(Body(wire)),
                     (GuildNewsPacket)await GuildNewsPacket.DeserializeFromStreamAsync(new MemoryStream(Body(wire)))
                 })
        {
            read.News.Should().BeEquivalentTo(packet, o => o.WithStrictOrdering());
        }
    }

    [Fact]
    public void GuildMemberList_SizeThatIsNotWholeRecords_IsRefused()
    {
        var body = Body(Serialize(new GuildMemberPacket { Members = [Member(0)] }));
        body[0] -= 1; // 41 instead of 42: one byte short of a whole record

        var read = () => GuildMemberPacket.Deserialize(body);

        read.Should().Throw<InvalidDataException>();
    }

    // PR #86 review: a size below the static part (4) must not become a huge array, and no array of records gets
    // past the read buffer (like CheckSize for byte arrays); 4108 = 4 + 38 × 108 is whole records, above 4096.
    [Theory]
    [InlineData((ushort)2)]
    [InlineData((ushort)4108)]
    public async Task RecordArray_SizeOutOfRange_IsRefusedAsync(ushort size)
    {
        var read = () => GuildMemberPacket.DeserializeFromStreamAsync(
            new MemoryStream(BitConverter.GetBytes(size))).AsTask();

        await read.Should().ThrowAsync<InvalidDataException>();
    }
}
