namespace Pallasite.Networking;

/// <summary>A stream of packets that says whether the connection behind it may send a packet larger than the read buffer</summary>
public interface ILargePacketStream
{
    bool MayReadLargePackets { get; }
}
