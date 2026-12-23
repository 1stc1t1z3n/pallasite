using System.Globalization;
using System.Text;
using Pallasite.Networking.Manifest;

namespace Pallasite.Release;

/// <summary>
/// Where a chunk lives: the pack (position in <see cref="ReleaseIndex.Packs"/>), the offset and stored length inside it, the
/// length once decoded, and whether it is zstd (otherwise stored as is). <c>Id</c> is the SHA-256 of the decoded bytes, lower-case hex.
/// </summary>
public sealed record Chunk(string Id, int Pack, long Offset, int StoredLength, int RawLength, bool Compressed);

/// <summary>
/// The index of a release (ADR-008): the packs, the chunks and, for each file, the chunks that make it up. Text, one record
/// per line, in exactly one form: a reader refuses anything that does not serialize back to the same bytes. Its hash is in the signed
/// manifest, as a file at <see cref="ManifestFilePath"/>.
/// </summary>
public sealed class ReleaseIndex
{
    public const string ManifestFilePath = "_release/index.idx";
    public const string Magic = "PALLASITE-INDEX 1";
    public const int MaxChunkBytes = 4 * 1024 * 1024;
    public const int MaxChunks = 2_000_000;
    public const int MaxBytes = 64 * 1024 * 1024;

    public int AverageChunkSize { get; }
    public IReadOnlyList<string> Packs { get; }
    public IReadOnlyList<Chunk> Chunks { get; }

    /// <summary>For each file (manifest path, ordinal order), the positions in <see cref="Chunks"/> of its chunks, in order</summary>
    public IReadOnlyDictionary<string, int[]> Files { get; }

    public ReleaseIndex(int averageChunkSize, IReadOnlyList<string> packs, IReadOnlyList<Chunk> chunks, IReadOnlyDictionary<string, int[]> files)
    {
        ArgumentNullException.ThrowIfNull(packs);
        ArgumentNullException.ThrowIfNull(chunks);
        ArgumentNullException.ThrowIfNull(files);
        AverageChunkSize = averageChunkSize;
        Packs = packs;
        Chunks = chunks;
        Files = files;
    }

    /// <summary>A pack is named by the SHA-256 of its bytes, so a name is never a path</summary>
    public static bool IsPackName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Length == 69 && name.EndsWith(".pack", StringComparison.Ordinal) && IsHex(name.AsSpan(0, 64));
    }

    private static bool IsHex(ReadOnlySpan<char> s)
    {
        foreach (var c in s)
        {
            if (!char.IsAsciiHexDigitLower(c)) return false;
        }

        return true;
    }

    public byte[] ToBytes()
    {
        var sb = new StringBuilder();
        sb.Append(Magic).Append(' ').Append(AverageChunkSize.ToString(CultureInfo.InvariantCulture)).Append('\n');
        foreach (var p in Packs) sb.Append("P ").Append(p).Append('\n');
        foreach (var c in Chunks)
        {
            sb.Append("C ").Append(c.Id).Append(' ').Append(c.Pack.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(c.Offset.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(c.StoredLength.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(c.RawLength.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(c.Compressed ? '1' : '0').Append('\n');
        }

        foreach (var (path, refs) in Files)
        {
            sb.Append("F ").Append(path).Append('\t')
                .AppendJoin(',', refs.Select(r => r.ToString(CultureInfo.InvariantCulture))).Append('\n');
        }

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>Reads an index and refuses everything the format does not allow (see ADR-008): the reader never trusts a number</summary>
    /// <exception cref="ReleaseFormatException"/>
    public static ReleaseIndex Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > MaxBytes) throw new ReleaseFormatException("Index: empty or too large");
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (ArgumentException e)
        {
            throw new ReleaseFormatException("Index: not UTF-8", e);
        }

        if (text[^1] != '\n') throw new ReleaseFormatException("Index: the last line is not ended");
        var lines = text.Split('\n');
        if (!lines[0].StartsWith(Magic + " ", StringComparison.Ordinal) ||
            !int.TryParse(lines[0].AsSpan(Magic.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var average) ||
            !ContentChunker.IsValidAverage(average))
            throw new ReleaseFormatException("Index: bad first line");

        var packs = new List<string>();
        var chunks = new List<Chunk>();
        var files = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var n = 1; n < lines.Length - 1; n++)
        {
            var line = lines[n];
            if (line.Length < 3 || line[1] != ' ') throw new ReleaseFormatException("Index: bad line " + (n + 1));
            var rest = line[2..];
            switch (line[0])
            {
                case 'P':
                    if (!IsPackName(rest)) throw new ReleaseFormatException("Index: bad pack name");
                    packs.Add(rest);
                    break;
                case 'C':
                    if (chunks.Count >= MaxChunks) throw new ReleaseFormatException("Index: too many chunks");
                    var chunk = ParseChunk(rest, packs.Count);
                    if (!ids.Add(chunk.Id)) throw new ReleaseFormatException("Index: a chunk is listed twice");
                    chunks.Add(chunk);
                    break;
                case 'F':
                    var tab = rest.IndexOf('\t', StringComparison.Ordinal);
                    if (tab < 1 || !IsSafePath(rest[..tab])) throw new ReleaseFormatException("Index: bad file line");
                    var refs = ParseRefs(rest[(tab + 1)..], chunks.Count);
                    if (!files.TryAdd(rest[..tab], refs)) throw new ReleaseFormatException("Index: a file is listed twice");
                    break;
                default:
                    throw new ReleaseFormatException("Index: unknown record");
            }
        }

        var index = new ReleaseIndex(average, packs, chunks, files);
        // one form only (order of records, no extra spaces, no leading zeros): what is read is what would be written
        if (!index.ToBytes().AsSpan().SequenceEqual(bytes)) throw new ReleaseFormatException("Index: not in its one form");
        var used = new bool[chunks.Count];
        foreach (var list in files.Values)
        {
            foreach (var r in list) used[r] = true;
        }

        if (used.Contains(false)) throw new ReleaseFormatException("Index: a chunk no file uses");
        return index;
    }

    private static bool IsSafePath(string path) => Networking.Manifest.ManifestPath.IsSafe(path);

    private static Chunk ParseChunk(string rest, int packCount)
    {
        var f = rest.Split(' ');
        if (f.Length != 6 || f[0].Length != 64 || !IsHex(f[0]) ||
            !int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out var pack) || pack >= packCount ||
            !long.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out var offset) || offset > long.MaxValue / 2 ||
            !int.TryParse(f[3], NumberStyles.None, CultureInfo.InvariantCulture, out var stored) ||
            !int.TryParse(f[4], NumberStyles.None, CultureInfo.InvariantCulture, out var raw) ||
            f[5] is not ("0" or "1"))
            throw new ReleaseFormatException("Index: bad chunk line");
        var compressed = f[5] == "1";
        if (raw is < 1 or > MaxChunkBytes || stored < 1 || (compressed ? stored >= raw : stored != raw))
            throw new ReleaseFormatException("Index: bad chunk sizes");
        return new Chunk(f[0], pack, offset, stored, raw, compressed);
    }

    private static int[] ParseRefs(string list, int chunkCount)
    {
        if (list.Length == 0) return [];
        var parts = list.Split(',');
        var refs = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out refs[i]) || refs[i] >= chunkCount)
                throw new ReleaseFormatException("Index: bad chunk reference");
        }

        return refs;
    }

    /// <summary>
    /// Checks the index against the manifest that carries it: the same files (all but the index itself), each made of chunks
    /// that add up to its size. A signed manifest and an index that agree on this leave the reader with nothing to guess.
    /// </summary>
    /// <exception cref="ReleaseFormatException"/>
    public void CheckAgainst(IReadOnlyList<ManifestFile> manifestFiles)
    {
        ArgumentNullException.ThrowIfNull(manifestFiles);
        var wanted = manifestFiles.Where(f => f.Path != ManifestFilePath).ToList();
        if (Files.Count != wanted.Count) throw new ReleaseFormatException("The index and the manifest list different files");
        foreach (var f in wanted)
        {
            if (!Files.TryGetValue(f.Path, out var refs) || refs.Sum(r => (long)Chunks[r].RawLength) != f.Size)
                throw new ReleaseFormatException("The index does not describe " + f.Path);
        }
    }
}
