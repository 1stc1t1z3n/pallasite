using System.Buffers.Binary;
using System.Reflection;
using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Game;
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

    /// <summary>The start is refused, never free ground with no walls and no safe zone: the message names the map, how many are damaged and the first</summary>
    [Theory]
    [InlineData(Damage.Short, "65532 bytes decoded in place of 65536")]
    [InlineData(Damage.Long, "its block is cut, broken or too long")]
    [InlineData(Damage.Cut, "its block is cut, broken or too long")]
    [InlineData(Damage.CutToNothing, "its block is empty")]
    public async Task ADamagedSectree_StopsTheStart_WithTheNameOfTheMap(Damage damage, string said)
    {
        var blocks = Walls();
        foreach (var s in new[] { 6, 9 })
        {
            blocks[s] = damage switch
            {
                Damage.Short => Stored(Whole(CELLS * CELLS - 1, 1)),
                Damage.Long => Stored(Whole(CELLS * CELLS + 1, 1)),
                Damage.Cut => blocks[s][..30_000],
                _ => []
            };
        }

        var start = () => ReadAsync(blocks);

        (await start.Should().ThrowAsync<FatalLoadException>())
            .WithMessage("Map m: 2 of the 16 sectrees of maps/m/server_attr are damaged. The first is (2, 1): " + said);
    }

    /// <summary>With the file cut in the block of (2, 1), in the four bytes of its size or before them, that one and the nine after it are lost</summary>
    [Theory]
    [InlineData(1_000)]
    [InlineData(2)]
    [InlineData(0)]
    public async Task AFileThatEndsTooSoon_StopsTheStart_WithTheNameOfTheMap(int left)
    {
        var blocks = Walls();
        var start = () => ReadAsync(blocks, 8 + blocks.Take(6).Sum(b => 4 + b.Length) + left);

        (await start.Should().ThrowAsync<FatalLoadException>())
            .WithMessage("Map m: 10 of the 16 sectrees of maps/m/server_attr are damaged. The first is (2, 1): the file ends inside it");
    }

    [Fact]
    public async Task AFileThatEndsInItsHeader_StopsTheStart_WithTheNameOfTheMap()
    {
        var start = () => ReadAsync(Walls(), 5);

        (await start.Should().ThrowAsync<FatalLoadException>()).WithMessage("Map m: maps/m/server_attr ends before its first sectree");
    }

    /// <summary>A size no block can have: refused without a buffer of that size</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public async Task ASizeThatCannotBe_StopsTheStart_WithTheNameOfTheMap(int size)
    {
        var start = () => ReadAsync(Walls(), firstSize: size);

        (await start.Should().ThrowAsync<FatalLoadException>())
            .WithMessage("Map m: 16 of the 16 sectrees of maps/m/server_attr are damaged. The first is (0, 0): the file ends inside it");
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

    /// <summary>The blocks of a map that is all wall</summary>
    private static byte[][] Walls() => [.. Enumerable.Range(0, 16).Select(_ => Stored(Whole(CELLS * CELLS, 1)))];

    /// <summary>A map of 4 x 4 sectrees named m, read from a file with these blocks, cut at a length or with a wrong size for the first block</summary>
    private async Task<IMapAttributeSet> ReadAsync(byte[][] blocks, int? cutAt = null, int? firstSize = null)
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

            if (firstSize is { } size)
            {
                stream.Position = 8;
                Write(stream, size);
            }

            if (cutAt is { } length) stream.SetLength(length);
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
