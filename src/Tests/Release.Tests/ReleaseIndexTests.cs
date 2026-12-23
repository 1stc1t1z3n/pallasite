using System.Text;
using AwesomeAssertions;
using Pallasite.Networking.Manifest;
using Pallasite.Release;
using Xunit;

namespace Release.Tests;

public sealed class ReleaseIndexTests : IDisposable
{
    private readonly ReleaseTestData _data = new();

    public void Dispose() => _data.Dispose();

    private string ValidIndex()
    {
        var release = _data.At("rel");
        ReleasePacker.Pack(_data.MakeTree("src"), release, new PackOptions(1, TimeSpan.FromDays(7), 16 * 1024));
        return Encoding.UTF8.GetString(ReleasePacker.ReadIndex(release).ToBytes());
    }

    [Fact]
    public void AnIndex_IsReadBackToTheSameBytes()
    {
        var text = ValidIndex();
        ReleaseIndex.Parse(Encoding.UTF8.GetBytes(text)).ToBytes().Should().Equal(Encoding.UTF8.GetBytes(text));
    }

    public static TheoryData<string> Mutations() => new()
    {
        "magic", "crlf", "no-final-newline", "bad-pack-name", "pack-out-of-range", "chunk-ref-out-of-range", "duplicate-chunk",
        "unused-chunk", "huge-raw", "stored-larger-than-raw", "uppercase-id", "extra-space", "path-escape", "unsorted-files", "empty",
    };

    [Theory]
    [MemberData(nameof(Mutations))]
    public void AnIndexThatTheFormatDoesNotAllow_IsRefused(string mutation)
    {
        var text = ValidIndex();
        var lines = text.Split('\n').ToList();
        var chunk = lines.FindIndex(l => l.StartsWith("C ", StringComparison.Ordinal));
        var file = lines.FindIndex(l => l.StartsWith("F data/a.bin", StringComparison.Ordinal));
        var fields = lines[chunk].Split(' ');
        string Chunk(Action<string[]> change)
        {
            var f = (string[])fields.Clone();
            change(f);
            return string.Join(' ', f);
        }

        switch (mutation)
        {
            case "magic": text = text.Replace("PALLASITE-INDEX 1", "PALLASITE-INDEX 2", StringComparison.Ordinal); break;
            case "crlf": text = text.Replace("\n", "\r\n", StringComparison.Ordinal); break;
            case "no-final-newline": text = text.TrimEnd('\n'); break;
            case "bad-pack-name": text = text.Replace(lines[1], "P ../../evil.pack", StringComparison.Ordinal); break;
            case "pack-out-of-range": lines[chunk] = Chunk(f => f[2] = "999"); text = string.Join('\n', lines); break;
            case "chunk-ref-out-of-range": lines[file] = lines[file].Split('\t')[0] + "\t" + "99999999"; text = string.Join('\n', lines); break;
            case "duplicate-chunk": lines.Insert(chunk + 1, lines[chunk]); text = string.Join('\n', lines); break;
            case "unused-chunk": lines.Insert(chunk, "C " + new string('a', 64) + " 0 0 10 10 0"); text = string.Join('\n', lines); break;
            case "huge-raw": lines[chunk] = Chunk(f => { f[4] = "99999999"; f[5] = "1"; }); text = string.Join('\n', lines); break;
            case "stored-larger-than-raw": lines[chunk] = Chunk(f => { f[5] = "1"; f[4] = f[3]; }); text = string.Join('\n', lines); break;
            case "uppercase-id": lines[chunk] = Chunk(f => f[1] = f[1].ToUpperInvariant()); text = string.Join('\n', lines); break;
            case "extra-space": lines[chunk] = lines[chunk].Replace(' ', '\t'); text = string.Join('\n', lines); break;
            case "path-escape": lines[file] = lines[file].Replace("F data/a.bin", "F ../a.bin", StringComparison.Ordinal); text = string.Join('\n', lines); break;
            case "unsorted-files":
                var first = lines.FindIndex(l => l.StartsWith("F ", StringComparison.Ordinal));
                (lines[first], lines[first + 1]) = (lines[first + 1], lines[first]);
                text = string.Join('\n', lines);
                break;
            case "empty": text = ""; break;
        }

        var act = () => ReleaseIndex.Parse(Encoding.UTF8.GetBytes(text));
        act.Should().Throw<ReleaseFormatException>();
    }

    [Fact]
    public void AnIndexThatDisagreesWithTheManifest_IsRefused()
    {
        var release = _data.At("rel");
        ReleasePacker.Pack(_data.MakeTree("src"), release, new PackOptions(1, TimeSpan.FromDays(7), 16 * 1024));
        var index = ReleasePacker.ReadIndex(release);
        var files = index.Files.Select(f => new ManifestFile(f.Key, new string('0', 64), index.Chunks.Count == 0 ? 0 : f.Value.Sum(r => (long)index.Chunks[r].RawLength))).ToList();
        index.CheckAgainst(files); // sizes agree
        var wrongSize = files.Select(f => f.Path == "data/a.bin" ? f with { Size = f.Size + 1 } : f).ToList();
        Assert.Throws<ReleaseFormatException>(() => index.CheckAgainst(wrongSize));
        Assert.Throws<ReleaseFormatException>(() => index.CheckAgainst(files.Skip(1).ToList()));
        Assert.Throws<ReleaseFormatException>(() => index.CheckAgainst([.. files, new ManifestFile("extra.bin", new string('0', 64), 1)]));
    }

    [Fact]
    public void AChunkThatIsNotTheChunk_IsRefused()
    {
        var release = _data.At("rel");
        ReleasePacker.Pack(_data.MakeTree("src"), release, new PackOptions(1, TimeSpan.FromDays(7), 16 * 1024));
        var index = ReleasePacker.ReadIndex(release);
        var chunk = index.Chunks.First(c => c.Compressed);
        var stored = new byte[chunk.StoredLength];
        using (var pack = File.OpenRead(Path.Combine(release, "packs", index.Packs[chunk.Pack])))
        {
            pack.Seek(chunk.Offset, SeekOrigin.Begin);
            pack.ReadExactly(stored);
        }

        ChunkCodec.Decode(chunk, stored).Should().NotBeNull();
        ChunkCodec.Decode(chunk, stored.AsSpan(1)).Should().BeNull("wrong length");
        var flipped = (byte[])stored.Clone();
        flipped[flipped.Length / 2] ^= 1;
        ChunkCodec.Decode(chunk, flipped).Should().BeNull("a flipped bit");
        ChunkCodec.Decode(chunk with { RawLength = chunk.RawLength - 1 }, stored).Should().BeNull("the declared length is the buffer: more output than that is refused");
        ChunkCodec.Decode(chunk with { Id = new string('0', 64) }, stored).Should().BeNull("not the chunk the index names");
    }

    private static readonly string Pack0 = new('a', 64);
    private static readonly string Id0 = new('b', 64);

    private static byte[] Text(string files) => Encoding.UTF8.GetBytes($"PALLASITE-INDEX 1 16384\nP {Pack0}.pack\nC {Id0} 0 0 10 10 0\n{files}");

    [Fact]
    public void AFileWithMoreChunksThanAFileCanHave_IsRefusedBeforeItsListIsRead()
    {
        var refs = string.Join(',', Enumerable.Repeat("0", ReleaseIndex.MaxChunksPerFile + 1));
        Assert.Throws<ReleaseFormatException>(() => ReleaseIndex.Parse(Text($"F a\t{refs}\n")));
        ReleaseIndex.Parse(Text("F a\t0\n")).Files["a"].Should().Equal(0);
    }

    [Theory]
    [InlineData("F a\t00\n")]
    [InlineData("F a\t+0\n")]
    [InlineData("F a\t0,\n")]
    [InlineData("F a\t 0\n")]
    [InlineData("F b\t0\nF a\t0\n")]
    [InlineData("F a\t0\nF a\t0\n")]
    public void ARecordThatIsNotInTheOneForm_IsRefused(string files) => Assert.Throws<ReleaseFormatException>(() => ReleaseIndex.Parse(Text(files)));

    [Fact]
    public void RecordsOutOfOrder_AreRefused()
    {
        var text = $"PALLASITE-INDEX 1 16384\nP {Pack0}.pack\nF a\t0\nC {Id0} 0 0 10 10 0\n";
        Assert.Throws<ReleaseFormatException>(() => ReleaseIndex.Parse(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void AnIndexOverTheLimit_IsRefusedWithoutBeingRead() =>
        Assert.Throws<ReleaseFormatException>(() => ReleaseIndex.Parse(new byte[ReleaseIndex.MaxBytes + 1]));
}
