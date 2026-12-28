using System.Reflection;
using AwesomeAssertions;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

/// <summary>
/// TPacketGCGuild (GC 75): header, size (2), sub header, then the body. The client splits its stream by that size, so it
/// has to be the whole packet, header included. One theory over every sub packet of the header: the size field against the
/// real bytes, so a sub packet added later without a sample fails here.
/// </summary>
public class GuildHeaderSizeTests
{
    private static readonly Dictionary<Type, (object Packet, byte[] Bytes)> Samples = new()
    {
        [typeof(GuildMemberOnlinePacket)] = Wire(new GuildMemberOnlinePacket { PlayerId = 1 }),
        [typeof(GuildMemberOfflinePacket)] = Wire(new GuildMemberOfflinePacket { PlayerId = 1 }),
        [typeof(GuildMemberPacket)] = Wire(new GuildMemberPacket { Members = [new GuildMember { PlayerId = 1, Name = "Ana" }, new GuildMember { PlayerId = 2, Name = "Rui" }] }),
        [typeof(GuildRankPacket)] = Wire(new GuildRankPacket { Ranks = [.. Enumerable.Range(0, 15).Select(i => new GuildRankDataPacket { Rank = (byte)i, Name = "r" })] }),
        [typeof(GuildMemberAddPacket)] = Wire(new GuildMemberAddPacket { PlayerId = 1 }),
        [typeof(GuildMemberRemovePacket)] = Wire(new GuildMemberRemovePacket { PlayerId = 1 }),
        [typeof(GuildRankPermissionPacket)] = Wire(new GuildRankPermissionPacket { Position = 3, Permissions = GuildRankPermissions.ADD_MEMBER }),
        [typeof(GuildInfo)] = Wire(new GuildInfo { MemberCount = 2, MaxMemberCount = 32, GuildId = 5, LeaderId = 1, Exp = 9, Level = 3, Name = "Lobos", Gold = 100, HasLand = true }),
        [typeof(GuildNewsPacket)] = Wire(new GuildNewsPacket { News = [new GuildNews { NewsId = 1, PlayerName = "Ana", Message = "Hello" }, new GuildNews { NewsId = 2, PlayerName = "Rui", Message = "Bye" }] }),
        [typeof(GuildMemberGradePacket)] = Wire(new GuildMemberGradePacket { PlayerId = 1, Grade = 5 }),
        [typeof(GuildMemberLeaderChangePacket)] = Wire(new GuildMemberLeaderChangePacket { PlayerId = 1, IsLeader = true }),
        [typeof(GuildInviteOutgoing)] = Wire(new GuildInviteOutgoing { GuildId = 5, GuildName = "Lobos" }),
        [typeof(GuildWarState)] = Wire(new GuildWarState { Guild = 1, Enemy = 2, Type = 0, Phase = GuildWarPhase.OnWar }),
        [typeof(GuildName)] = Wire(new GuildName { Id = 5, Name = "Lobos" }),
        [typeof(GuildWarList)] = Wire(new GuildWarList { Pairs = [new GuildWarPair { First = 1, Second = 2 }, new GuildWarPair { First = 3, Second = 4 }] }),
        [typeof(GuildWarEndList)] = Wire(new GuildWarEndList { Pairs = [new GuildWarPair { First = 1, Second = 2 }] }),
        [typeof(GuildWarPoint)] = Wire(new GuildWarPoint { Gaining = 1, Other = 2, Points = -2 }),
        [typeof(GuildSkillList)] = Wire(new GuildSkillList { Points = 3, Levels = [0, 1, 2, 3, 4, 5, 7, 0, 0, 0, 0, 0], Spirit = 300, SpiritMax = 2300 }),
    };

    private static (object, byte[]) Wire<T>(T packet) where T : IPacketSerializable
    {
        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);
        return (packet, bytes);
    }

    private static IEnumerable<Type> SubPackets() => typeof(GuildInfo).Assembly.GetTypes()
        .Where(t => t.GetCustomAttribute<PacketAttribute>() is { Header: 0x4B, Direction: EDirection.OUTGOING })
        .OrderBy(t => t.Name);

    public static TheoryData<string> Names() => [.. SubPackets().Select(t => t.Name)];

    // the window of the guild shows its money (TPacketGCGuildInfo), byte for byte
    [Fact]
    public void GuildInfo_CarriesTheMoneyOfTheGuild()
    {
        var (_, bytes) = Wire(new GuildInfo { MemberCount = 2, MaxMemberCount = 32, GuildId = 5, LeaderId = 1, Exp = 9, Level = 3, Name = "Lobos", Gold = 2_000_000_000 });

        Convert.ToHexString(bytes).Should().Be("4B270008" + "0200" + "2000" + "05000000" + "01000000" + "09000000" + "03" +
                                               "4C6F626F730000000000000000" + "00943577" + "00");
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void SizeField_IsTheWholePacket(string name)
    {
        var type = SubPackets().Single(t => t.Name == name);
        Samples.Should().ContainKey(type, "a new 0x4B sub packet needs a sample here");
        var (packet, bytes) = Samples[type];

        bytes[0].Should().Be(0x4B);
        BitConverter.ToUInt16(bytes, 1).Should().Be((ushort)bytes.Length, "the size field is the whole packet");
        // the property says what the wire says, so nobody reads a wrong number from it
        ((ushort)type.GetProperty("Size")!.GetValue(packet)!).Should().Be((ushort)bytes.Length);
        bytes[3].Should().Be(type.GetProperty(nameof(IPacketSerializable.SubHeader))!.GetValue(null) is byte sub ? sub : (byte)0xFF);
    }
}
