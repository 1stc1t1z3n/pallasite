using AwesomeAssertions;
using Pallasite.Game.Marks;
using Xunit;

namespace Game.Tests;

/// <summary>The guild marks' sheets and the LZO1X writer, read back by a reader of the test's own</summary>
public class MarkSheetTests
{
    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1, 0, 16, 0)]
    [InlineData(32, 0, 0, 12)]
    [InlineData(4, 1, 0, 0)]
    [InlineData(127, 7, 48, 36)] // row 3, column 31
    [InlineData(1279, 79, 48, 36)]
    public void AMark_LiesInItsBlock(int number, int block, int x, int y)
    {
        var picture = new byte[768];
        picture.AsSpan().Fill(1);
        picture[767] = 9; // the bottom right pixel's alpha

        var blocks = MarkSheets.Draw([(number, picture)]);

        blocks.Should().HaveCount(80).And.OnlyContain(b => b.Length == 12288);
        blocks[block][(y * 64 + x) * 4].Should().Be(1);
        blocks[block][((y + 11) * 64 + x + 15) * 4 + 3].Should().Be(9);
        blocks.Sum(b => b.Count(v => v != 0)).Should().Be(768);
    }

    [Fact]
    public void TheCrc_IsTheOneOfZip() => MarkSheets.Crc32("123456789"u8).Should().Be(0xCBF43926);

    [Fact]
    public void AnEmptyBlock_PacksSmall_AndEveryKindOfBlockComesBack()
    {
        Lzo1x.Compress(new byte[12288]).Length.Should().BeLessThan(64);
        var state = 7u;
        byte Noise() => (byte)((state = state * 1103515245 + 12345) >> 16);
        var noise = Enumerable.Range(0, 12288).Select(_ => Noise()).ToArray();
        var mixed = (byte[])noise.Clone();
        // runs of every length around the limits, with 0 to 20 other bytes between them
        for (var (at, n) = (0, 1); at + 600 < mixed.Length; at += n + n % 21, n++) mixed.AsSpan(at, n % 320).Clear();
        var picture = new byte[768];
        picture.AsSpan().Fill(200);

        foreach (var block in new[] { new byte[12288], noise, mixed, MarkSheets.Draw([(33, picture)])[0], [1, 2, 3, 4, 5] })
        {
            Unpack(Lzo1x.Compress(block)).Should().Equal(block);
        }
    }

    /// <summary>The instructions of the public description that a stream of literals and far copies has; anything else fails the test</summary>
    private static byte[] Unpack(byte[] packed)
    {
        var output = new List<byte>();
        var at = 0;
        var literals = 0; // what the last instruction left: 0, 1-3, or 4 for a run
        if (packed[0] > 17)
        {
            literals = packed[0] - 17;
            Copy(literals);
            at = 1 + literals;
        }

        while (true)
        {
            var op = packed[at++];
            if (op < 16)
            {
                literals.Should().Be(0, "after literals this byte is a short copy, which the writer never makes");
                var run = op == 0 ? 18 + Length(0) : 3 + op;
                Copy(run);
                at += run;
                literals = 4;
                continue;
            }

            if (op == 0x11)
            {
                packed[at..].Should().Equal(0, 0);
                return [.. output];
            }

            (op & 0xE0).Should().Be(0x20);
            var length = 2 + (op & 31);
            if ((op & 31) == 0) length = 33 + Length(0);
            var word = packed[at] | (packed[at + 1] << 8);
            at += 2;
            var from = output.Count - ((word >> 2) + 1);
            for (var i = 0; i < length; i++) output.Add(output[from + i]);
            literals = word & 3;
            Copy(literals);
        }

        void Copy(int run)
        {
            var start = packed[0] > 17 && output.Count == 0 && at == 0 ? 1 : at;
            output.AddRange(packed.AsSpan(start, run));
        }

        int Length(int total)
        {
            for (; packed[at] == 0; at++) total += 255;
            return total + packed[at++];
        }
    }
}
