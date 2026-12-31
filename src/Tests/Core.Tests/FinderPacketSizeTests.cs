using System.Reflection;
using AwesomeAssertions;
using Pallasite.API.Packets.Finder;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

/// <summary>
/// The party finder packets (docs/design/social/party-finder.md, section 6, PF-02): the sizes of the table with no entries and with the most, none above
/// 4,096 (the read buffer), the size field the whole packet, and nothing in the headers 0xED to 0xEF.
/// </summary>
public class FinderPacketSizeTests
{
    private static byte[] Wire<T>(T packet) where T : IPacketSerializable
    {
        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);
        return bytes;
    }

    private static T[] Many<T>(int count) where T : new() => [.. Enumerable.Range(0, count).Select(_ => new T())];

    public static TheoryData<string, int> Cases() => new()
    {
        { "Targets", 0 }, { "Targets", PartyFinderTargets.MaxEntries },
        { "Parties", 0 }, { "Parties", PartyFinderParties.PerPage },
        { "Drops", 0 }, { "Drops", PartyFinderDrops.MaxRows },
        { "Mine", 0 }, { "Mine", 16 }, // the leader of 8 with 8 asks
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Size_IsTheTableOfTheDesign_AndTheSizeFieldIsTheWholePacket(string name, int count)
    {
        (byte[] bytes, int expected) = name switch
        {
            "Targets" => (Wire(new PartyFinderTargets { Entries = Many<FinderTargetEntry>(count) }), 9 + 61 * count),
            "Parties" => (Wire(new PartyFinderParties { Entries = Many<FinderPartyEntry>(count) }), 11 + 221 * count),
            "Drops" => (Wire(new PartyFinderDrops { Rows = Many<FinderDropEntry>(count) }), 16 + 18 * count),
            _ => (Wire(new PartyFinderMine { Entries = Many<FinderMineEntry>(count) }), 17 + 32 * count),
        };

        bytes.Should().HaveCount(expected);
        bytes.Length.Should().BeLessThanOrEqualTo(4096);
        BitConverter.ToUInt16(bytes, 1).Should().Be((ushort)expected, "the size is the whole packet");
    }

    [Fact]
    public void FullWindow_IsTheSizesOfTheDesign()
    {
        // 3,669 + 2,221 + 3,616 (a packet of drops: 200 rows) and 529 on a full party
        Wire(new PartyFinderTargets { Entries = Many<FinderTargetEntry>(60) }).Length.Should().Be(3669);
        Wire(new PartyFinderParties { Entries = Many<FinderPartyEntry>(10) }).Length.Should().Be(2221);
        Wire(new PartyFinderDrops { Rows = Many<FinderDropEntry>(200) }).Length.Should().Be(3616);
        Wire(new PartyFinderMine { Entries = Many<FinderMineEntry>(16) }).Length.Should().Be(529);
    }

    [Fact]
    public void Headers_AreE8ToECOnly()
    {
        var headers = typeof(PartyFinderGet).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(PartyFinderGet).Namespace && t.GetCustomAttribute<PacketAttribute>() is not null)
            .Select(t => t.GetCustomAttribute<PacketAttribute>()!.Header).Distinct().Order().ToArray();

        headers.Should().Equal(0xE8, 0xE9, 0xEA, 0xEB, 0xEC);
    }
}
