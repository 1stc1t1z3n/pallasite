#pragma warning disable CA2000 // tests: the keys live as long as the test
using System.Security.Cryptography;
using AwesomeAssertions;
using Pallasite.ManifestTool;
using Pallasite.Networking.Manifest;
using Pallasite.Release;
using Xunit;

namespace Release.Tests;

public sealed class ReleasePackerTests : IDisposable
{
    private static readonly DateTimeOffset Issued = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly ReleaseTestData _data = new();

    private static readonly string[] FolderAndFile = ["Data/x", "data/y", "data"];

    public void Dispose() => _data.Dispose();

    private static PackOptions Options(long version = 1, int average = 16 * 1024) => new(version, TimeSpan.FromDays(7), average, Issued);

    /// <summary>The bytes of a file as the pack and the index say they are, the way a patcher would put them together</summary>
    private static byte[] Rebuild(string release, ReleaseIndex index, string path)
    {
        using var all = new MemoryStream();
        foreach (var r in index.Files[path])
        {
            var chunk = index.Chunks[r];
            using var pack = File.OpenRead(Path.Combine(release, "packs", index.Packs[chunk.Pack]));
            pack.Seek(chunk.Offset, SeekOrigin.Begin);
            var stored = new byte[chunk.StoredLength];
            pack.ReadExactly(stored);
            var raw = ChunkCodec.Decode(chunk, stored);
            raw.Should().NotBeNull();
            all.Write(raw!);
        }

        return all.ToArray();
    }

    [Fact]
    public void TheChunks_CoverTheData_WithinTheirLimits()
    {
        var data = ReleaseTestData.Blob(2_000_000, 7);
        var chunks = ContentChunker.Split(data, 16 * 1024).ToList();
        chunks.Sum(c => c.Length).Should().Be(data.Length);
        chunks.Select(c => c.Offset).Should().BeInAscendingOrder();
        chunks.Take(chunks.Count - 1).Should().OnlyContain(c => c.Length >= 4 * 1024 && c.Length <= 64 * 1024);
        ContentChunker.Split([], 16 * 1024).Should().BeEmpty();
    }

    [Fact]
    public void AnInsertion_ChangesOnlyTheChunksNearIt()
    {
        var data = ReleaseTestData.Blob(2_000_000, 7);
        var changed = data[..1_000_000].Concat(new byte[100].Select(_ => (byte)7)).Concat(data[1_000_000..]).ToArray();
        string[] Ids(byte[] d) => ContentChunker.Split(d, 16 * 1024).Select(c => Convert.ToHexString(SHA256.HashData(d.AsSpan(c.Offset, c.Length)))).ToArray();
        var before = Ids(data);
        var after = Ids(changed);
        after.Count(id => !before.Contains(id)).Should().BeLessThanOrEqualTo(3, "boundaries come back after the insertion");
        before.Length.Should().BeGreaterThan(40);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(3 * 1024)]
    [InlineData(20 * 1024)]
    public void AnAverageThatIsNotAPowerOfTwoInRange_IsRefused(int average) =>
        ContentChunker.IsValidAverage(average).Should().BeFalse();

    [Fact]
    public void AReleaseCanBeRebuiltFileByFile_AndTheManifestCoversTheIndex()
    {
        var source = _data.MakeTree("src");
        var release = _data.At("rel");
        var result = ReleasePacker.Pack(source, release, Options());
        result.Files.Should().Be(Directory.GetFiles(source, "*", SearchOption.AllDirectories).Length);

        var index = ReleasePacker.ReadIndex(release);
        foreach (var (path, hash) in ReleaseTestData.Hashes(source))
        {
            Convert.ToHexString(SHA256.HashData(Rebuild(release, index, path))).Should().Be(hash, path);
        }

        // signed, the manifest names the index by its hash: a reader that opens it knows which index to trust
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var manifestBytes = File.ReadAllBytes(Path.Combine(release, "manifest.json"));
        ManifestSigning.TryOpen(manifestBytes, ManifestSigning.Sign(key, manifestBytes), [key], Issued.AddHours(1), 0, null, out var verified)
            .Should().Be(ManifestError.None);
        var entry = verified!.Manifest.Files.Single(f => f.Path == ReleaseIndex.ManifestFilePath);
        entry.Matches(File.ReadAllBytes(Path.Combine(release, "index", entry.Sha256 + ".idx"))).Should().BeTrue();
        index.CheckAgainst(verified.Manifest.Files);
    }

    [Fact]
    public void TheSameFolder_GivesTheSameBytes()
    {
        var source = _data.MakeTree("src");
        ReleasePacker.Pack(source, _data.At("one"), Options());
        ReleasePacker.Pack(source, _data.At("two"), Options());
        var one = Directory.EnumerateFiles(_data.At("one"), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_data.At("one"), f)).Order().ToList();
        var two = Directory.EnumerateFiles(_data.At("two"), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_data.At("two"), f)).Order().ToList();
        two.Should().Equal(one);
        one.Should().Contain(f => f.StartsWith("packs", StringComparison.Ordinal) && f.EndsWith(".pack", StringComparison.Ordinal));
        foreach (var f in one) File.ReadAllBytes(Path.Combine(_data.At("two"), f)).Should().Equal(File.ReadAllBytes(Path.Combine(_data.At("one"), f)), f);
    }

    [Fact]
    public void ANewRelease_OnlyStoresTheChunksThatAreNew()
    {
        ReleasePacker.Pack(_data.MakeTree("v1"), _data.At("rel1"), Options(1));
        var second = ReleasePacker.Pack(_data.MakeTree("v2", 2), _data.At("rel2"), Options(2), _data.At("rel1"));
        second.NewChunks.Should().BeLessThan(second.Chunks / 2);
        Directory.GetFiles(_data.At("rel2"), "*.pack", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length).Should().Be(second.NewPackBytes);
        Directory.GetFiles(_data.At("rel2"), "*.pack", SearchOption.AllDirectories).Should().HaveCount(second.NewPacks);

        // the index of the second release also points into the first release's packs: together they rebuild every file
        var index = ReleasePacker.ReadIndex(_data.At("rel2"));
        index.Packs.Should().Contain(ReleasePacker.ReadIndex(_data.At("rel1")).Packs[0]);
        var bucket = _data.At("bucket");
        foreach (var dir in new[] { "rel1", "rel2" })
        {
            foreach (var f in Directory.GetFiles(Path.Combine(_data.At(dir), "packs"), "*.pack"))
            {
                Directory.CreateDirectory(Path.Combine(bucket, "packs"));
                File.Copy(f, Path.Combine(bucket, "packs", Path.GetFileName(f)), true);
            }
        }

        foreach (var (path, hash) in ReleaseTestData.Hashes(_data.At("v2")))
        {
            Convert.ToHexString(SHA256.HashData(Rebuild(bucket, index, path))).Should().Be(hash, path);
        }
    }

    [Theory]
    [InlineData("a.txt", "x", true)]
    [InlineData("_release/x", "x", false)]
    public void TheReservedFolder_IsRefused(string relative, string content, bool fine)
    {
        var dir = _data.At("src");
        Directory.CreateDirectory(Path.Combine(dir, Path.GetDirectoryName(relative)!));
        File.WriteAllText(Path.Combine(dir, relative), content);
        var act = () => ReleasePacker.Pack(dir, _data.At("rel"), Options());
        if (fine) act.Should().NotThrow();
        else act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void BadOptions_AndAnOutputInsideTheSource_AreRefused()
    {
        var source = _data.MakeTree("src");
        var rel = _data.At("rel");
        Assert.Throws<ArgumentException>(() => ReleasePacker.Pack(source, rel, Options(0)));
        Assert.Throws<ArgumentException>(() => ReleasePacker.Pack(source, rel, Options(1) with { ValidFor = TimeSpan.FromDays(15) }));
        Assert.Throws<ArgumentException>(() => ReleasePacker.Pack(source, rel, Options(1, 5000)));
        Assert.Throws<ArgumentException>(() => ReleasePacker.Pack(source, Path.Combine(source, "out"), Options()));
    }

    [Fact]
    public void ThePackTool_ThenSign_ThenVerify_Works_AndVerifyFindsTheIndex()
    {
        var source = _data.MakeTree("src");
        var release = _data.At("rel");
        var (priv, pub) = (_data.At("k.pem"), _data.At("k.pub"));
        Run("keygen", priv, pub).Should().Be(0);
        Run("pack", source, "--out", release, "--version", "3", "--valid-days", "7", "--average", "16384").Should().Be(0);
        File.Exists(Path.Combine(release, "manifest.json.sig")).Should().BeFalse("the packer never signs");
        Run("sign", Path.Combine(release, "manifest.json"), "--key", priv).Should().Be(0);
        Run("verify", Path.Combine(release, "manifest.json"), "--key", pub, "--folder", source).Should().Be(0);
    }

    private static int Run(params string[] args) => Program.Run(args, TextWriter.Null, TextWriter.Null);

    [Fact]
    public void PathsThatDifferOnlyInCase_AreRefused_AndOthersAreNot()
    {
        Assert.Throws<ArgumentException>(() => ReleasePacker.RefuseCaseCollisions(["a/B.txt", "a/b.txt"]));
        Assert.Throws<ArgumentException>(() => ReleasePacker.RefuseCaseCollisions(FolderAndFile));
        Assert.Throws<ArgumentException>(() => ReleasePacker.RefuseCaseCollisions(["Maps", "maps/a"]));
        ReleasePacker.RefuseCaseCollisions(["a/b.txt", "a/c.txt", "A.txt", "ab/b.txt"]);
    }

    [Fact]
    public void WhatARunThatWasCutLeftBehind_IsCleanedAtTheStart()
    {
        var rel = _data.At("rel");
        Directory.CreateDirectory(Path.Combine(rel, "packs"));
        var open = Path.Combine(rel, "packs", "open-0.tmp");
        File.WriteAllText(open, "half a pack");
        ReleasePacker.Pack(_data.MakeTree("src"), rel, Options());
        File.Exists(open).Should().BeFalse();
        Directory.GetFiles(rel, "*.tmp", SearchOption.AllDirectories).Should().BeEmpty();
    }
}
