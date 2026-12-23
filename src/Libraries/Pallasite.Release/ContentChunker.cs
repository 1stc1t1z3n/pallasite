using System.Numerics;

namespace Pallasite.Release;

/// <summary>
/// Content-defined chunking with a gear hash: a boundary depends on the last 64 bytes only, so an insertion or a deletion moves
/// the boundaries near it and leaves the rest where they were. Sizes are between average/4 and average*4. The table and the
/// rule are part of the format (ADR-009): changing either changes every chunk of every release.
/// </summary>
public static class ContentChunker
{
    public const int MinAverage = 4 * 1024;
    public const int MaxAverage = 1024 * 1024;

    private static readonly ulong[] Gear = MakeGear();

    private static ulong[] MakeGear()
    {
        // xorshift64 from a fixed seed: the same table on every machine and every runtime
        var table = new ulong[256];
        ulong s = 0x9E3779B97F4A7C15;
        for (var i = 0; i < table.Length; i++)
        {
            s ^= s << 13;
            s ^= s >> 7;
            s ^= s << 17;
            table[i] = s;
        }

        return table;
    }

    /// <summary>Whether <paramref name="average"/> is a power of two the chunker accepts</summary>
    public static bool IsValidAverage(int average) =>
        average is >= MinAverage and <= MaxAverage && BitOperations.IsPow2(average);

    /// <summary>The chunks of <paramref name="data"/>, in order, covering it exactly; empty data has none</summary>
    public static IEnumerable<(int Offset, int Length)> Split(byte[] data, int average)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!IsValidAverage(average)) throw new ArgumentOutOfRangeException(nameof(average), "A power of two from 4 KiB to 1 MiB");
        return SplitCore(data, average);
    }

    private static IEnumerable<(int Offset, int Length)> SplitCore(byte[] data, int average)
    {
        var min = average / 4;
        var max = average * 4;
        var shift = 64 - BitOperations.Log2((uint)average);
        var pos = 0;
        while (pos < data.Length)
        {
            var remain = data.Length - pos;
            if (remain <= min)
            {
                yield return (pos, remain);
                yield break;
            }

            var limit = Math.Min(remain, max);
            ulong fp = 0;
            var length = limit;
            for (var i = min; i < limit; i++)
            {
                fp = (fp << 1) + Gear[data[pos + i]];
                if ((fp >> shift) == 0)
                {
                    length = i + 1;
                    break;
                }
            }

            yield return (pos, length);
            pos += length;
        }
    }
}
