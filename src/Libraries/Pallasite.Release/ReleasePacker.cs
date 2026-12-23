using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Pallasite.Networking.Manifest;

namespace Pallasite.Release;

/// <summary>What a release is made with. The same folder and the same options give the same packs and the same index</summary>
/// <param name="Version">The manifest version (it only goes up)</param>
/// <param name="ValidFor">The manifest validity, up to <see cref="ManifestSigning.MaxValidity"/></param>
/// <param name="AverageChunkSize">A power of two from 4 KiB to 1 MiB; 64 KiB is a good start</param>
/// <param name="IssuedAt">The manifest's issue date; null means now. Only the manifest has dates, so this is all a repeatable run needs to fix</param>
public sealed record PackOptions(
    long Version,
    TimeSpan ValidFor,
    int AverageChunkSize = 64 * 1024,
    DateTimeOffset? IssuedAt = null,
    IReadOnlyList<ManifestRealm>? Realms = null,
    string? NextSigningKey = null,
    int CompressionLevel = ReleasePacker.DefaultCompressionLevel);

public sealed record PackResult(int Files, int Chunks, int NewChunks, int NewPacks, long RawBytes, long NewPackBytes, long IndexBytes, long ManifestBytes);

/// <summary>
/// Makes a release folder from a source folder: <c>packs/&lt;sha256&gt;.pack</c> (only the chunks the previous release did not have),
/// <c>index/&lt;sha256&gt;.idx</c> and <c>manifest.json</c>. It does not sign: the signature is a separate, offline step
/// (<c>pallasite-manifest sign</c>), and the manifest is written last, so a folder uploaded in the order packs, index, manifest, signature
/// never names a file that is not there yet.
/// </summary>
public static class ReleasePacker
{
    public const int DefaultCompressionLevel = 3;
    public const long MaxFileBytes = 1L << 30;
    private const long PackTarget = 32L << 20;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <param name="source">The folder to release; it must not contain a folder named <c>_release</c></param>
    /// <param name="output">The release folder (made if missing)</param>
    /// <param name="previous">The release folder of the version before, or null: chunks it already has are not stored again</param>
    public static PackResult Pack(string source, string output, PackOptions options, string? previous = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(source);
        ArgumentException.ThrowIfNullOrEmpty(output);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Version < 1) throw new ArgumentException("The version starts at 1", nameof(options));
        if (options.ValidFor <= TimeSpan.Zero || options.ValidFor > ManifestSigning.MaxValidity)
            throw new ArgumentException("The validity must be above zero and up to " + ManifestSigning.MaxValidity.TotalDays + " days", nameof(options));
        if (!ContentChunker.IsValidAverage(options.AverageChunkSize)) throw new ArgumentException("Bad average chunk size", nameof(options));
        source = Path.GetFullPath(source);
        output = Path.GetFullPath(output);
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException(source);
        // an output inside the source would be packed into itself
        if (output.StartsWith(Path.TrimEndingDirectorySeparator(source) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The release folder cannot be inside the source folder");
        Directory.CreateDirectory(Path.Combine(output, "packs"));
        Directory.CreateDirectory(Path.Combine(output, "index"));
        // what a run that was cut left behind: a pack that was never named, a file that was being written
        foreach (var leftover in Directory.EnumerateFiles(output, "*.tmp", SearchOption.AllDirectories)) File.Delete(leftover);

        var previousIndex = previous is null ? null : ReadIndex(previous);
        var known = new Dictionary<string, Chunk>(StringComparer.Ordinal);
        foreach (var c in previousIndex?.Chunks ?? []) known[c.Id] = c;
        var packs = new List<string>(previousIndex?.Packs ?? []);
        var chunks = new List<Chunk>();
        var position = new Dictionary<string, int>(StringComparer.Ordinal);
        var files = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        var manifestFiles = new List<ManifestFile>();
        using var writer = new PackWriter(output);
        var buffer = ArrayPool<byte>.Shared.Rent((int)ZstandardEncoder.GetMaxCompressedLength(options.AverageChunkSize * 4));
        long raw = 0;
        var fresh = 0;
        try
        {
            var listed = Directory.EnumerateFiles(source, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
                .Select(f => (Full: f, Relative: Path.GetRelativePath(source, f).Replace('\\', '/')))
                .OrderBy(f => f.Relative, StringComparer.Ordinal)
                .ToList();
            RefuseCaseCollisions(listed.Select(f => f.Relative));
            foreach (var file in listed)
            {
                if (!ManifestPath.IsSafe(file.Relative)) throw new ArgumentException("Path not allowed in a manifest: " + file.Relative);
                if (file.Relative.StartsWith("_release/", StringComparison.OrdinalIgnoreCase) || file.Relative.Equals("_release", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("The folder _release is reserved: " + file.Relative);
                // a link would make the release describe something that is not in the folder
                if (HasReparsePoint(file.Full, source)) throw new ArgumentException("A link is not allowed in the folder: " + file.Relative);
                var length = new FileInfo(file.Full).Length;
                if (length > MaxFileBytes) throw new ArgumentException($"{file.Relative} is larger than {MaxFileBytes >> 20} MiB");
                var data = File.ReadAllBytes(file.Full);
                manifestFiles.Add(new ManifestFile(file.Relative, Convert.ToHexStringLower(SHA256.HashData(data)), data.Length));
                var refs = new List<int>();
                foreach (var (offset, count) in ContentChunker.Split(data, options.AverageChunkSize))
                {
                    var span = data.AsSpan(offset, count);
                    var id = Convert.ToHexStringLower(SHA256.HashData(span));
                    if (!position.TryGetValue(id, out var at))
                    {
                        at = chunks.Count;
                        position[id] = at;
                        if (known.TryGetValue(id, out var old))
                        {
                            chunks.Add(old);
                        }
                        else
                        {
                            var compressed = ZstandardEncoder.TryCompress(span, buffer, out var written, options.CompressionLevel, 0) && written < count - count / 20;
                            var stored = compressed ? buffer.AsSpan(0, written) : span;
                            var (pack, packOffset) = writer.Append(stored);
                            // provisional: a pack is named by its hash, known only when it is closed
                            chunks.Add(new Chunk(id, -1 - pack, packOffset, stored.Length, count, compressed));
                            fresh++;
                        }
                    }

                    refs.Add(at);
                    raw += count;
                }

                files[file.Relative] = [.. refs];
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        var created = writer.Finish();
        var firstNew = packs.Count;
        packs.AddRange(created);
        for (var i = 0; i < chunks.Count; i++)
        {
            if (chunks[i].Pack < 0) chunks[i] = chunks[i] with { Pack = firstNew - 1 - chunks[i].Pack };
        }

        // a pack of the previous release that nothing in this one uses is left out of the index (it stays on the server until cleaned up)
        var used = chunks.Select(c => c.Pack).Distinct().Order().ToList();
        var renumber = used.Select((p, i) => (p, i)).ToDictionary(t => t.p, t => t.i);
        for (var i = 0; i < chunks.Count; i++) chunks[i] = chunks[i] with { Pack = renumber[chunks[i].Pack] };
        var index = new ReleaseIndex(options.AverageChunkSize, used.Select(p => packs[p]).ToList(), chunks, files);
        var indexBytes = index.ToBytes();
        var indexHash = Convert.ToHexStringLower(SHA256.HashData(indexBytes));
        WriteAtomic(Path.Combine(output, "index", indexHash + ".idx"), indexBytes);

        manifestFiles.Add(new ManifestFile(ReleaseIndex.ManifestFilePath, indexHash, indexBytes.Length));
        manifestFiles.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        var issued = options.IssuedAt ?? DateTimeOffset.UtcNow;
        var manifest = ManifestSigning.Serialize(new ReleaseManifest(ReleaseManifest.CurrentFormat, options.Version, issued, issued + options.ValidFor,
            manifestFiles, options.Realms ?? [], options.NextSigningKey));
        // the manifest goes last: whoever reads it finds everything it names
        WriteAtomic(Path.Combine(output, "manifest.json"), manifest);
        var signature = Path.Combine(output, "manifest.json.sig");
        if (File.Exists(signature)) File.Delete(signature); // it signed the manifest that was here before
        return new PackResult(manifestFiles.Count - 1, chunks.Count, fresh, created.Count, raw, writer.Bytes, indexBytes.Length, manifest.Length);
    }

    /// <summary>The index of a release folder this tool made (read from its own manifest, without verifying a signature: it is the operator's own folder)</summary>
    public static ReleaseIndex ReadIndex(string releaseFolder)
    {
        ArgumentException.ThrowIfNullOrEmpty(releaseFolder);
        var manifest = JsonSerializer.Deserialize<ReleaseManifest>(File.ReadAllBytes(Path.Combine(releaseFolder, "manifest.json")), Web)
                       ?? throw new ReleaseFormatException("Empty manifest");
        var entry = manifest.Files.SingleOrDefault(f => f.Path == ReleaseIndex.ManifestFilePath) ?? throw new ReleaseFormatException("The manifest has no index");
        var bytes = File.ReadAllBytes(Path.Combine(releaseFolder, "index", entry.Sha256 + ".idx"));
        if (!entry.Matches(bytes)) throw new ReleaseFormatException("The index does not match the manifest");
        var index = ReleaseIndex.Parse(bytes);
        index.CheckAgainst(manifest.Files);
        return index;
    }

    /// <summary>
    /// Two paths that differ only in upper and lower case are two files on Linux and one on Windows (and on a Mac's default disk): a release
    /// that holds both cannot be installed on a player's machine. Refused when the release is made, so that it is never signed.
    /// </summary>
    /// <exception cref="ArgumentException"/>
    public static void RefuseCaseCollisions(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (seen.TryGetValue(path, out var other) && other != path)
                throw new ArgumentException($"These paths differ only in case, and are one file on Windows: {other} and {path}");
            seen[path] = path;
        }

        // a folder and a file with the same name apart from the case collide too (a/B and A/b/c is fine; a and A/b is not)
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in seen.Values)
        {
            for (var i = path.IndexOf('/', StringComparison.Ordinal); i > 0; i = path.IndexOf('/', i + 1)) folders.Add(path[..i]);
        }

        foreach (var path in seen.Values)
        {
            if (folders.Contains(path)) throw new ArgumentException($"A file and a folder have the same name, apart from the case: {path}");
        }
    }

    private static bool HasReparsePoint(string file, string root)
    {
        for (var path = file; path.Length > root.Length; path = Path.GetDirectoryName(path)!)
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return true;
        }

        return false;
    }

    private static void WriteAtomic(string path, byte[] data)
    {
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, data);
        File.Move(temporary, path, true);
    }

    private sealed class PackWriter(string release) : IDisposable
    {
        private readonly List<string> _names = [];
        private FileStream? _file;
        private IncrementalHash? _hash;
        private string? _temporary;

        public long Bytes { get; private set; }

        public (int Pack, long Offset) Append(ReadOnlySpan<byte> data)
        {
            if (_file is null)
            {
                _temporary = Path.Combine(release, "packs", "open-" + _names.Count + ".tmp");
                _file = new FileStream(_temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
                _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            }

            var at = (_names.Count, _file.Position);
            _file.Write(data);
            _hash!.AppendData(data);
            Bytes += data.Length;
            if (_file.Position >= PackTarget) Close();
            return at;
        }

        private void Close()
        {
            if (_file is null) return;
            _file.Flush(true);
            _file.Dispose();
            _file = null;
            var name = Convert.ToHexStringLower(_hash!.GetHashAndReset()) + ".pack";
            _hash.Dispose();
            _hash = null;
            File.Move(_temporary!, Path.Combine(release, "packs", name), true);
            _names.Add(name);
        }

        /// <summary>An abandoned pack stays as open-N.tmp: never served, never named</summary>
        public void Dispose()
        {
            _file?.Dispose();
            _hash?.Dispose();
        }

        public List<string> Finish()
        {
            Close();
            return _names;
        }
    }
}
