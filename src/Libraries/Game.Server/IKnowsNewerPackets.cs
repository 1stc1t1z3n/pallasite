namespace Pallasite.Game;

/// <summary>A connection that may be sent the packets of the headers 0xE0 to 0xEF (it sent one): the game connection, and the fake one of the benchmarks</summary>
internal interface IKnowsNewerPackets
{
    bool KnowsNewerPackets { get; }
}
