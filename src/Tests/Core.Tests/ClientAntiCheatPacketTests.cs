using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

/// <summary>
/// S2-21: the packets the original client sends about itself (its anti-cheat answers and foreign logins) are read by
/// their size, counted in the limits, and dropped. Sizes are literals taken from the client's structs
/// (TPacketCGLogin5, TPacketCGRunupMatrixAnswer, TPacketCGNEWCIBNPasspodAnswer, TPacketHSCheck, TPacketXTrapCSVerify),
/// so a change of the table fails here. No packet 200 exists in the client.
/// </summary>
public class ClientAntiCheatPacketTests
{
    // header, size on the wire (sequence byte included where the client sends it), the client's struct
    public static TheoryData<byte, int> Packets => new()
    {
        { 0x74, 51 }, // TPacketCGLogin5: 1 + 33 + 16, then the sequence byte
        { 0xC9, 7 }, // TPacketCGRunupMatrixAnswer: 1 + 5, then the sequence byte
        { 0xCA, 11 }, // TPacketCGNEWCIBNPasspodAnswer: 1 + 9, then the sequence byte
        { 0xCB, 403 }, // TPacketHSCheck: 1 + (400 + 2), no sequence byte
        { 0xCC, 129 }, // TPacketXTrapCSVerify: 1 + 128, no sequence byte
    };

    [Theory]
    [MemberData(nameof(Packets))]
    public void TheTableHoldsTheClientsSize(byte header, int size) =>
        OriginalClientPackets.Sizes[header].Should().Be(size);

    [Fact]
    public void Header200_IsNotAPacketOfTheClient() => OriginalClientPackets.Sizes.Should().NotContainKey(200);

    [Theory]
    [MemberData(nameof(Packets))]
    public async Task ThePacketIsSkippedWhole_AndTheNextOneIsReadAsync(byte header, int size)
    {
        // text of the packet: line breaks, an escape and a password-looking word: a changed client writes what it wants
        var attack = new Attack { Unknown = [0, 0], Vid = 1_000_000, SkillMotion = (ESkill)53 };
        var bytes = new byte[size + attack.GetSize()];
        "\r\n\u001b[2Jpassword=hunter2\n"u8.CopyTo(bytes.AsSpan(1));
        bytes[0] = header;
        attack.Serialize(bytes, size);
        var log = new Capture<PacketReader>();

        using var stream = new MemoryStream(bytes);
        var results = await GetReader(log).EnumerateAsync(stream, TestContext.Current.CancellationToken)
            .ToArrayAsync(cancellationToken: TestContext.Current.CancellationToken);

        results.Should().HaveCount(2);
        results[0].Should().BeSameAs(SkippedPacket.For(header)); // counted by the connection, handled by nobody
        results[1].Should().BeEquivalentTo(attack);
        log.Lines.Should().NotBeEmpty().And.OnlyContain(l => !l.Contains("hunter2") && !l.Contains('\u001b') && !l.Contains('\n'));
    }

    private static IPacketReader GetReader(ILogger<PacketReader> log) =>
        new ServiceCollection()
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddSingleton(log)
            .AddKeyedSingleton<IPacketManager>(HostingOptions.MODE_GAME, (_, _) =>
                new PacketManager(NullLogger<PacketManager>.Instance, [typeof(Attack)],
                    skippedSizes: OriginalClientPackets.Sizes))
            .AddKeyedSingleton<IPacketReader, PacketReader>(HostingOptions.MODE_GAME)
            .BuildServiceProvider()
            .GetRequiredKeyedService<IPacketReader>(HostingOptions.MODE_GAME);

    private sealed class Capture<T> : ILogger<T>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }
}
