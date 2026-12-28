using System.Reflection;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

/// <summary>A packet with a field that holds a secret is marked <see cref="ISensitivePacket"/>: its logs are redacted
/// and its read buffer is cleared. A new packet with such a field fails here until it is marked.</summary>
public class SensitivePacketMarkedTests
{
    private static readonly Regex SecretName =
        new("password|passwd|pwd|secret|code|key|token|pin$|hash", RegexOptions.IgnoreCase);

    // Legitimate exceptions, as "Type.Property": a field with such a name that holds no secret. Keep it short and say why.
    private static readonly HashSet<string> NotSecret =
    [
        "MarketReply.Code", // the result code of a market request (Listed, Bought, TooFast...), not a code of the account
        "PartyFinderReply.Code", // the result code of an answer (ok, full, gone...), not a code anyone types or keeps
    ];

    /// <summary>Its last two fields are the pair of the guild mark connection, under names the check below does not see</summary>
    [Fact]
    public void TheCharacterList_IsSensitive() => typeof(Characters).Should().BeAssignableTo<ISensitivePacket>();

    [Fact]
    public void PacketsWithASecretField_AreSensitive()
    {
        var unmarked = typeof(PacketAttribute).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<PacketAttribute>() is not null && !t.IsAssignableTo(typeof(ISensitivePacket)))
            .SelectMany(t => t.GetProperties().Where(p => SecretName.IsMatch(p.Name)).Select(p => $"{t.Name}.{p.Name}"))
            .Where(n => !NotSecret.Contains(n))
            .ToArray();

        unmarked.Should().BeEmpty("these fields look like secrets: mark the packet ISensitivePacket, or list it in NotSecret");
    }
}
