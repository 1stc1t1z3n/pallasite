using System.Reflection;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

/// <summary>
/// docs/design/client/client-packets.md, "Packets only a newer client knows": the one place where a client's author reads the headers that the original client
/// does not have. It fails when a packet of the headers 0xE0 to 0xEF is not in the table, when a (header, direction) is used twice, when a class or a
/// size of the table is not the code's, and when a header is used inside a reserved range.
/// </summary>
public class NewerClientPacketsDocTests
{
    private sealed record Row(byte? From, byte? To, string Direction, string? Packet, string Size)
    {
        public bool Reserved => Packet is null;
    }

    private static readonly Regex Header = new(@"^0x([0-9A-F]{2})(?: to 0x([0-9A-F]{2}))?$");

    private static List<Row> Table()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "design", "client", "client-packets.md"))) dir = dir.Parent;
        dir.Should().NotBeNull("the page is in the repository");
        var text = File.ReadAllText(Path.Combine(dir!.FullName, "docs", "design", "client", "client-packets.md"));
        var start = text.IndexOf("<!-- newer-packets:start -->", StringComparison.Ordinal);
        var end = text.IndexOf("<!-- newer-packets:end -->", StringComparison.Ordinal);
        (start >= 0 && end > start).Should().BeTrue("the table has its markers");
        var rows = new List<Row>();
        foreach (var line in text[start..end].Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("| 0x", StringComparison.Ordinal)))
        {
            var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            var m = Header.Match(cells[0]);
            m.Success.Should().BeTrue($"the header of '{line}' is 0xNN or 0xNN to 0xNN");
            var from = Convert.ToByte(m.Groups[1].Value, 16);
            byte? to = m.Groups[2].Success ? Convert.ToByte(m.Groups[2].Value, 16) : null;
            rows.Add(new Row(from, to, cells[1], cells[2] == "-" ? null : cells[2], cells[3]));
        }

        return rows;
    }

    private static IEnumerable<(Type Type, PacketAttribute Attribute)> Packets() => typeof(PacketAttribute).Assembly.GetTypes()
        .Select(t => (Type: t, Attribute: t.GetCustomAttribute<PacketAttribute>()))
        .Where(x => x.Attribute is not null)
        .Select(x => (x.Type, x.Attribute!));

    private static string Direction(EDirection direction) => direction == EDirection.INCOMING ? "client to server" : "server to client";

    [Fact]
    public void AHeaderAndDirection_AreUsedOnce()
    {
        var used = Table().Where(r => !r.Reserved).Select(r => $"{r.From:X2} {r.Direction}").ToList();

        used.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void EveryPacketOfTheNewHeaders_IsInTheTable_WithTheSameDirection()
    {
        var table = Table();
        foreach (var (type, attribute) in Packets().Where(p => p.Attribute.Header is >= 0xE0 and <= 0xEF))
        {
            table.Should().Contain(r => r.Packet == type.Name && r.From == attribute.Header && r.Direction == Direction(attribute.Direction),
                $"{type.Name} (0x{attribute.Header:X2}) is in the table of client-packets.md");
        }
    }

    [Fact]
    public void EveryClassOfTheTable_IsAPacketWithThatHeaderAndDirection_AndThatSize()
    {
        var packets = Packets().ToList();
        foreach (var row in Table().Where(r => !r.Reserved))
        {
            var found = packets.Where(p => p.Type.Name == row.Packet).ToList();
            found.Should().ContainSingle($"{row.Packet} is a packet of the protocol");
            var (type, attribute) = found[0];
            attribute.Header.Should().Be(row.From!.Value, row.Packet);
            Direction(attribute.Direction).Should().Be(row.Direction, row.Packet);
            if (!int.TryParse(row.Size, out var size)) continue;
            var packet = (IPacketSerializable)Activator.CreateInstance(type)!;
            ((int)packet.GetSize()).Should().Be(size, $"the size of {row.Packet} with no entries");
        }
    }

    [Fact]
    public void NothingIsUsedInsideAReservedRange()
    {
        var table = Table();
        foreach (var reserved in table.Where(r => r.Reserved))
        {
            var (from, to) = (reserved.From!.Value, reserved.To ?? reserved.From!.Value);
            table.Where(r => !r.Reserved).Should().NotContain(r => r.From >= from && r.From <= to, $"0x{from:X2} to 0x{to:X2} are reserved");
            Packets().Should().NotContain(p => p.Attribute.Header >= from && p.Attribute.Header <= to, $"no packet may use 0x{from:X2} to 0x{to:X2} while they are reserved");
        }
    }
}
