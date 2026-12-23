#pragma warning disable CA5394 // test data: a seeded generator is the point
using System.Security.Cryptography;
using System.Text;

namespace Release.Tests;

/// <summary>A folder of made-up files and a place to put releases; deleted with the test</summary>
public sealed class ReleaseTestData : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "pallasite-release-tests-" + Guid.NewGuid().ToString("N"));

    public ReleaseTestData() => Directory.CreateDirectory(Root);

    public string At(string name) => Path.Combine(Root, name);

    public void Dispose() => Directory.Delete(Root, true);

    /// <summary>Half noise, half repeated blocks: compresses a little, like textures do</summary>
    public static byte[] Blob(int size, int seed)
    {
        var random = new Random(seed);
        var b = new byte[size];
        random.NextBytes(b);
        for (var i = 0; i + 8192 < size; i += 16384) Array.Copy(b, 0, b, i + 4096, 4096);
        return b;
    }

    public string MakeTree(string name, int version = 1)
    {
        var dir = At(name);
        void Put(string relative, byte[] data)
        {
            var path = Path.Combine(dir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }

        var a = Blob(1_500_000, 1);
        Put("data/a.bin", version == 1 ? a : [.. a[..600_000], .. Blob(1000, 9), .. a[600_000..]]); // 1000 bytes inserted in the middle
        Put("data/b.bin", Blob(800_000, 2));
        for (var i = 1; i <= 4; i++)
        {
            var text = string.Concat(Enumerable.Range(0, 500).Select(n => $"{i}:{n}:{(version == 2 && i == 2 ? "changed" : "same")};"));
            Put($"maps/m{i}.txt", Encoding.UTF8.GetBytes(text));
        }

        if (version == 2) Put("data/new.bin", Blob(300_000, 3));
        Put("empty.dat", []);
        Put("tiny.txt", "x"u8.ToArray());
        return dir;
    }

    public static Dictionary<string, string> Hashes(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => System.IO.Path.GetRelativePath(root, f).Replace('\\', '/'), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
}
