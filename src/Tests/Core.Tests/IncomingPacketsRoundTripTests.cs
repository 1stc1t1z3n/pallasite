using AutoBogus;
using AwesomeAssertions;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

/// <summary>
/// The protocol library is used from both sides: a client (the headless one) serializes the packets the server reads. Each incoming packet, filled
/// with random values, is written into a buffer of exactly its own <c>GetSize()</c> bytes and read back by the server's reader
/// </summary>
public class IncomingPacketsRoundTripTests
{
    public static TheoryData<Type> GamePackets() => [.. ProtocolPackets.Game(EDirection.INCOMING).Select(t => t)];

    [Theory]
    [MemberData(nameof(GamePackets))]
    public async Task AnIncomingPacket_SerializedAsAClientIsInItsOwnSize_AndReadBackAsItWasAsync(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var generate = typeof(AutoFaker).GetMethods().First(m => m.Name == "Generate" && m.IsGenericMethodDefinition && m.GetParameters().All(p => p.IsOptional || p.ParameterType == typeof(Action<IAutoGenerateConfigBuilder>)));
        var packet = (IPacketSerializable)generate.MakeGenericMethod(type).Invoke(null, new object?[generate.GetParameters().Length])!;

        FixArrayLengths(packet, type);

        var bytes = new byte[packet.GetSize()]; // exactly: one byte more or less than the packet writes is a bug of GetSize or of the serializer
        packet.Serialize(bytes);

        using var stream = new MemoryStream(bytes);
        var results = await NetworkingTests.GetReader(4096, ProtocolPackets.Game(EDirection.INCOMING))
            .EnumerateAsync(stream, TestContext.Current.CancellationToken)
            .ToArrayAsync(cancellationToken: TestContext.Current.CancellationToken);

        // the random values do not always fit the fixed arrays and strings of a packet, so what is compared is what goes on the wire:
        // what the server read, written again, is the same bytes
        var read = (IPacketSerializable)results.Should().ContainSingle().Which;
        read.GetType().Should().Be(type);
        var again = new byte[read.GetSize()];
        read.Serialize(again);
        again.Should().Equal(bytes);
    }

    /// <summary>The fixed arrays of a packet have the length the packet starts with; a random array of another length is not a packet of the wire</summary>
    private static void FixArrayLengths(object packet, Type type)
    {
        if (type.GetConstructor(Type.EmptyTypes) is not { } ctor) return; // built from its values: nothing to restore
        var fresh = ctor.Invoke(null);
        foreach (var property in type.GetProperties().Where(p => p.PropertyType.IsArray && p.CanWrite))
        {
            var want = ((Array?)property.GetValue(fresh))?.Length;
            if (property.GetValue(packet) is not Array have || want is null || have.Length == want) continue;
            var resized = Array.CreateInstance(property.PropertyType.GetElementType()!, want.Value);
            Array.Copy(have, resized, Math.Min(have.Length, want.Value));
            var element = property.PropertyType.GetElementType()!;
            if (!element.IsValueType && element.GetConstructor(Type.EmptyTypes) is not null)
            {
                for (var i = 0; i < resized.Length; i++) resized.SetValue(resized.GetValue(i) ?? Activator.CreateInstance(element), i);
            }

            property.SetValue(packet, resized);
        }
    }
}
