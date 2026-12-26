using System.Buffers.Binary;
using System.Reflection;
using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Game.Services;
using Xunit;

namespace Core.Tests;

/// <summary>The terrain read from <c>server_attr</c>: every cell of every sectree keeps its flags, whatever the server keeps them in</summary>
public sealed class MapAttributeProviderTests : IDisposable
{
    private const int CELLS = 128, CELL = 50, SECTREE = CELLS * CELL;
    private static readonly Coordinates Corner = new(25_600, 51_200);
    private readonly Warnings _log = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("qc-attr-").FullName;

    [Fact]
    public async Task EveryCellKeepsItsFlags()
    {
        // 4 x 4 sectrees (one map unit): mixed ones, and whole ones of each kind, some of them twice
        var written = new uint[16][];
        for (var s = 0; s < written.Length; s++)
        {
            written[s] = new uint[CELLS * CELLS];
            for (var i = 0; i < CELLS * CELLS; i++)
                written[s][i] = (s % 4) switch { 0 => (uint)(i * 7 + s) & 0x87, 1 => 1, 2 => 0, _ => i == s ? 0x80u : 4 };
        }

        var read = await ReadAsync([.. written.Select(Stored)]);

        Wrong(read, written).Should().Be(0);
        _log.Lines.Should().BeEmpty();
        // the whole ones of a kind are one object: 8 mixed ones, one all wall and one all free
        var kept = (Array)read.GetType().GetField("_sectreesAttrs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(read)!;
        kept.Cast<object>().Distinct(ReferenceEqualityComparer.Instance).Should().HaveCount(10);
    }

    public enum Damage { Short, Long, Cut, CutToNothing }

    /// <summary>One line names the map, however many are damaged; the ground there is free and every other sectree keeps its cells</summary>
    [Theory]
    [InlineData(Damage.Short, "65532 bytes")]
    [InlineData(Damage.Long, "-1 bytes")]
    [InlineData(Damage.Cut, "-1 bytes")]
    [InlineData(Damage.CutToNothing, "0 bytes")]
    public async Task ADamagedSectree_IsSaidOnceWithTheNameOfTheMap(Damage damage, string said)
    {
        var written = Enumerable.Range(0, 16).Select(_ => Whole(CELLS * CELLS, 1)).ToArray();
        var blocks = written.Select(Stored).ToArray();
        foreach (var s in new[] { 6, 9 })
        {
            blocks[s] = damage switch
            {
                Damage.Short => Stored(Whole(CELLS * CELLS - 1, 1)),
                Damage.Long => Stored(Whole(CELLS * CELLS + 1, 1)),
                Damage.Cut => blocks[s][..30_000],
                _ => []
            };
            written[s] = Whole(CELLS * CELLS, 0);
        }

        var read = await ReadAsync(blocks);

        Wrong(read, written).Should().Be(0);
        _log.Lines.Should().ContainSingle().Which.Should().StartWith("Error Map m: 2 of the 16 sectrees").And.Contain("(2, 1): " + said);
    }

    [Fact]
    public async Task FlagsAboveTheLowByte_AreSaidOnceForTheMap()
    {
        var written = Enumerable.Range(0, 16).Select(s => Whole(CELLS * CELLS, s % 2 == 0 ? 0x0101u : 0x8000_0004u)).ToArray();

        var read = await ReadAsync([.. written.Select(Stored)]);

        Wrong(read, [.. written.Select(cells => Whole(cells.Length, cells[0] & 0xFF))]).Should().Be(0);
        _log.Lines.Should().ContainSingle().Which.Should().StartWith("Warning Map m: ").And.Contain("0x80000100");
    }

    private static uint[] Whole(int cells, uint flags) => [.. Enumerable.Repeat(flags, cells)];

    /// <summary>A map of 4 x 4 sectrees named m, read from a file with these blocks</summary>
    private async Task<IMapAttributeSet> ReadAsync(byte[][] blocks)
    {
        var file = Path.Combine(_folder, "maps", "m", "server_attr");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await using (var stream = File.Create(file))
        {
            Write(stream, 4);
            Write(stream, 4);
            foreach (var block in blocks)
            {
                Write(stream, block.Length);
                await stream.WriteAsync(block, TestContext.Current.CancellationToken);
            }
        }

        using var files = new PhysicalFileProvider(_folder);
        return (await new MapAttributeProvider(files, _log).GetAttributesAsync("m", Corner, 1, 1, TestContext.Current.CancellationToken))!;
    }

    /// <summary>How many cells are not the ones expected</summary>
    private static int Wrong(IMapAttributeSet read, uint[][] expected)
    {
        var wrong = 0;
        for (var s = 0; s < expected.Length; s++)
        for (var i = 0; i < CELLS * CELLS; i++)
        {
            var at = Corner + new Coordinates((uint)(s % 4 * SECTREE + i % CELLS * CELL), (uint)(s / 4 * SECTREE + i / CELLS * CELL));
            if (read.GetAttributesAt(at) != (EMapAttributes)expected[s][i]) wrong++;
        }

        return wrong;
    }

    /// <summary>What an administrator sees: the warnings and the errors</summary>
    private sealed class Warnings : ILogger<MapAttributeProvider>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Lines.Add($"{logLevel} {formatter(state, exception)}");
        }
    }

    private static void Write(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>The cells as one run of literals: valid to the decompressor, with nothing compressed</summary>
    private static byte[] Stored(uint[] cells)
    {
        var length = cells.Length * 4 - 18;
        var zeros = (length - 1) / 255;
        byte[] block = [.. new byte[1 + zeros], (byte)(length - zeros * 255), .. new byte[cells.Length * 4], 0x11, 0, 0];
        for (var i = 0; i < cells.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(2 + zeros + i * 4), cells[i]);
        return block;
    }

    public void Dispose() => Directory.Delete(_folder, true);
}
