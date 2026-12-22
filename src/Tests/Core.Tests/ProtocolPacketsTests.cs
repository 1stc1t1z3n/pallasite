using System.Reflection;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite;
using Pallasite.API.Core.Models;
using Pallasite.Auth.Packets;
using Pallasite.Core.Packets;
using Pallasite.Game;
using Pallasite.Networking;
using Pallasite.Networking.Cipher;
using Xunit;

namespace Core.Tests;

/// <summary>
/// The protocol library (SB-04): each server reads the same packets as when they lived in Auth.Server, Core and
/// CorePluginAPI, and the library depends on nothing of the servers.
/// </summary>
public class ProtocolPacketsTests
{
    private static readonly Assembly Protocol = typeof(ProtocolPackets).Assembly;

    [Fact]
    public void Auth_IsTheLoginPacketsAndTheHandshake()
    {
        ProtocolPackets.Auth(EDirection.INCOMING).Concat(ProtocolPackets.Auth(EDirection.OUTGOING)).Distinct()
            .Should().BeEquivalentTo([
                typeof(LoginRequest), typeof(LoginSuccess), typeof(LoginFailed), typeof(GcHandshake), typeof(GcPhase),
                typeof(ClientVersion), typeof(MinClientVersion), typeof(CipherHello), typeof(CipherAccept)
            ]);
    }

    [Fact]
    public void Game_IsEveryOtherPacket_AndBothHaveTheHandshake()
    {
        var all = Protocol.GetTypes()
            .Where(x => typeof(IPacketSerializable).IsAssignableFrom(x) && x.GetCustomAttribute<PacketAttribute>() != null)
            .ToArray();
        var auth = ProtocolPackets.Auth(EDirection.INCOMING).Concat(ProtocolPackets.Auth(EDirection.OUTGOING)).ToHashSet();
        var game = ProtocolPackets.Game(EDirection.INCOMING).Concat(ProtocolPackets.Game(EDirection.OUTGOING)).ToHashSet();

        game.Should().BeEquivalentTo(all.Where(x => !auth.Contains(x) || x.Namespace is "Pallasite.Core.Packets" or "Pallasite.Networking.Cipher"));
        // the cipher negotiation (ADR-005) is read by both servers, like the handshake
        game.Intersect(auth).Should().BeEquivalentTo([typeof(GcHandshake), typeof(GcPhase), typeof(CipherHello), typeof(CipherAccept)]);
    }

    [Theory]
    [InlineData(EDirection.INCOMING)]
    [InlineData(EDirection.OUTGOING)]
    public void EachServer_HasOnePacketPerHeader(EDirection direction)
    {
        // PacketManager throws on two packets with the same header (and sub header)
        _ = new PacketManager(NullLogger<PacketManager>.Instance, ProtocolPackets.Auth(direction));
        _ = new PacketManager(NullLogger<PacketManager>.Instance, ProtocolPackets.Game(direction));
    }

    /// <summary>
    /// The servers read only the packets of <see cref="ProtocolPackets"/>: a packet declared elsewhere would never be
    /// registered, without a warning. The auth server's assembly is checked in Auth.Tests.
    /// </summary>
    [Fact]
    public void NoPacket_OutsideTheProtocol()
    {
        PacketsIn(typeof(ItemData).Assembly, typeof(GameServer).Assembly, typeof(PallasiteHost).Assembly)
            .Should().BeEmpty("packets live in Pallasite.Protocol (ProtocolPackets)");
    }

    /// <summary>Types with <see cref="PacketAttribute"/> in the assemblies</summary>
    public static IEnumerable<string> PacketsIn(params Assembly[] assemblies) =>
        assemblies.SelectMany(x => x.GetTypes())
            .Where(x => x.GetCustomAttribute<PacketAttribute>() != null)
            .Select(x => x.FullName!);

    [Fact]
    public void Protocol_DependsOnNothingOfTheServers()
    {
        Protocol.GetReferencedAssemblies().Select(x => x.Name!)
            .Should().NotContain(x => x.StartsWith("Pallasite", StringComparison.Ordinal) ||
                                      x.StartsWith("Core", StringComparison.Ordinal) ||
                                      x.Contains("EntityFramework", StringComparison.Ordinal) ||
                                      x.Contains("Redis", StringComparison.Ordinal) ||
                                      x.Contains("Hosting", StringComparison.Ordinal) ||
                                      x.Contains("AspNetCore", StringComparison.Ordinal));
    }
}
