using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pallasite.Networking.Manifest;

namespace Pallasite.Release;

/// <summary>
/// Brings an installed folder to the release a signed manifest describes (ADR-009), fetching only what the folder does not already hold.
/// In this order, and any refusal leaves the files as they were:
/// manifest (signature first, ADR-006) -> index (its hash is in the manifest) -> the chunks that are missing (each checked against its id) ->
/// every changed file built beside the folder and checked against the manifest -> a journal -> the files moved into place.
/// The updater keeps its own state in <c>_release/</c> inside the folder. It needs no privileges: it writes only in that folder, and only talks outward.
/// </summary>
public sealed class ReleaseUpdater
{
    public const string StateFolder = "_release";
    private const int MaxGap = 64 * 1024;
    private const int MaxRange = 8 << 20;
    private const long SpaceMargin = 64L << 20;
    private const long ProgressStep = 1L << 20;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly string _root;
    private readonly string _state;
    private readonly string _staging;
    private readonly IReleaseSource _source;
    private readonly IReadOnlyList<ECDsa> _keys;
    private readonly UpdaterOptions _options;
    private long _bytes;
    private long _reused;
    private int _requests;
    private int _chunksDownloaded;

    public ReleaseUpdater(string folder, IReleaseSource source, IReadOnlyList<ECDsa> trustedKeys, UpdaterOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(trustedKeys);
        _root = Path.GetFullPath(folder);
        _state = Path.Combine(_root, StateFolder);
        _staging = Path.Combine(_state, "staging");
        _source = source;
        _keys = trustedKeys;
        _options = options ?? new UpdaterOptions();
    }

    /// <summary>
    /// Updates the folder to the newest release the source offers. With <paramref name="repair"/> every file is hashed and the ones that
    /// are wrong or missing are built again (the cost is reading the whole folder). Safe to run again after any failure: what was fetched is kept.
    /// </summary>
    /// <exception cref="UpdateException">The release was refused, or the update cannot be completed</exception>
    public async Task<UpdateResult> UpdateAsync(bool repair = false, CancellationToken cancellationToken = default)
    {
        // it needs no rights, so it does not run with them: a junction swapped in between two steps could only matter to a process that can write anywhere
        if ((_options.IsPrivileged ?? (() => Environment.IsPrivilegedProcess))())
            throw new UpdateException(UpdateFailure.ElevatedRights,
                "This updater needs no administrator rights and will not run with them. Close it and start it again in the usual way (not \"Run as administrator\", not with sudo).");
        try
        {
            Directory.CreateDirectory(_state);
        }
        catch (UnauthorizedAccessException e)
        {
            throw new UpdateException(UpdateFailure.CannotWrite, "The folder cannot be written (permission): " + e.Message);
        }
        catch (IOException e) when (IsDiskFull(e))
        {
            throw new UpdateException(UpdateFailure.NotEnoughSpace, "The disk is full; free some space and run the update again");
        }
        catch (IOException e)
        {
            throw new UpdateException(UpdateFailure.CannotWrite, $"The updater's folder {StateFolder} cannot be made (is there a file of that name?): " + e.Message);
        }

        FileStream gate;
        try
        {
            gate = new FileStream(Path.Combine(_state, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (UnauthorizedAccessException e)
        {
            throw new UpdateException(UpdateFailure.CannotWrite, "The folder cannot be written (permission): " + e.Message);
        }
        catch (IOException e) when (IsDiskFull(e))
        {
            throw new UpdateException(UpdateFailure.NotEnoughSpace, "The disk is full; free some space and run the update again");
        }
        catch (IOException e) when (IsSharingViolation(e))
        {
            throw new UpdateException(UpdateFailure.Busy, "Another update of this folder is running");
        }
        catch (IOException e)
        {
            // not the same as busy: the lock file could not be opened for another reason (a name, a disk, a read-only folder)
            throw new UpdateException(UpdateFailure.CannotWrite, "The folder's lock file cannot be opened: " + e.Message);
        }

        await using (gate.ConfigureAwait(false))
        {
            _bytes = _reused = _requests = _chunksDownloaded = 0;
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return await RunAsync(repair, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException e) when (IsDiskFull(e))
                {
                    throw new UpdateException(UpdateFailure.NotEnoughSpace, "The disk is full; free some space and run the update again (what was fetched is kept)");
                }
                catch (Exception e) when (attempt < _options.Retries && e is IOException or HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(_options.RetryDelay, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    // Windows: 32 sharing violation, 33 lock violation. Elsewhere the lock is an advisory lock that .NET reports as an IOException with its own text and no
    // dedicated code, so any other IOException on the lock file there is taken as "in use" unless it says it is something else
    private static bool IsSharingViolation(IOException e) =>
        OperatingSystem.IsWindows() ? (e.HResult & 0xFFFF) is 32 or 33 : e is not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException);

    private static bool IsDiskFull(IOException e) => (e.HResult & 0xFFFF) is 112 or 39 or 28;

    /// <summary>
    /// What the folder holds, without the network: null if nothing is installed. A player may start the game while offline when <c>Error</c> is None
    /// (the stored manifest is signed by a trusted key and has not expired); with another error the installed files may still be there, but the release is
    /// no longer vouched for
    /// </summary>
    public InstalledRelease? ReadInstalled()
    {
        var manifestFile = Path.Combine(_state, "manifest.json");
        var signatureFile = Path.Combine(_state, "manifest.json.sig");
        if (!File.Exists(manifestFile) || !File.Exists(signatureFile)) return null;
        FileStream gate;
        try
        {
            // the folder's lock, without waiting: while an update runs, the record is being moved and says nothing yet
#pragma warning disable CA2000 // disposed by the using below, on every path that gets past this try
            gate = new FileStream(Path.Combine(_state, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
#pragma warning restore CA2000
        }
        catch (IOException e) when (IsSharingViolation(e))
        {
            return new InstalledRelease(0, null, ManifestError.Malformed, false, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new InstalledRelease(0, null, ManifestError.Malformed);
        }

        using (gate)
        try
        {
            // looked for again with the lock held: an update that began a moment ago may have written its journal
            if (File.Exists(Path.Combine(_state, "pending.txt"))) return null;
            var now = _options.Clock.GetUtcNow();
            var state = ReadState();
            // what RunAsync passes: an older signed manifest put into the folder does not count
            var error = ManifestSigning.TryOpen(File.ReadAllBytes(manifestFile), File.ReadAllBytes(signatureFile), _keys, now, state.Version, state.Hash, out var verified);
            // the same check as UpdateAsync makes: with the clock set back, an expired manifest would count again
            var behind = state.LastSeen is { } seen && now < seen - ManifestSigning.ClockSkew;
            return new InstalledRelease(verified?.Manifest.Version ?? state.Version, verified?.Manifest.ExpiresAt, error, behind);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new InstalledRelease(0, null, ManifestError.Malformed);   // a file that cannot be read vouches for nothing
        }
    }

    private async Task<UpdateResult> RunAsync(bool repair, CancellationToken ct)
    {
        if (File.Exists(Path.Combine(_state, "pending.txt"))) ApplyPending("finish"); // a commit that was cut short: finish it first
        _options.Progress?.Report(new UpdateProgress("check", 0, 0));

        byte[] manifestBytes, signature;
        try
        {
            manifestBytes = await _source.GetAsync("manifest.json", ManifestSigning.MaxManifestBytes, ct).ConfigureAwait(false);
            signature = await _source.GetAsync("manifest.json.sig", ManifestSigning.SignatureSize, ct).ConfigureAwait(false);
        }
        catch (ReleaseFormatException e)
        {
            throw new UpdateException(UpdateFailure.ManifestRefused, "The server's answer is not a manifest: " + e.Message);
        }

        _requests += 2;
        _bytes += manifestBytes.Length + signature.Length;

        var state = ReadState();
        var now = _options.Clock.GetUtcNow();
        if (state.LastSeen is { } seen && now < seen - ManifestSigning.ClockSkew)
            throw new UpdateException(UpdateFailure.ClockBehind, "The clock is behind the last time this folder was updated; an old manifest could look valid");
        var error = ManifestSigning.TryOpen(manifestBytes, signature, _keys, now, state.Version, state.Hash, out var verified);
        if (error != ManifestError.None) throw new UpdateException(UpdateFailure.ManifestRefused, "Manifest refused: " + error, error);
        var manifest = verified!.Manifest;

        var indexEntry = manifest.Files.SingleOrDefault(f => f.Path == ReleaseIndex.ManifestFilePath)
                         ?? throw new UpdateException(UpdateFailure.IndexRefused, "The manifest has no index");
        // the updater's own folder is not for a manifest to write in
        // on Windows "_Release/x" is the same folder: the comparison ignores case
        if (manifest.Files.Any(f => f.Path != ReleaseIndex.ManifestFilePath && (f.Path.StartsWith(StateFolder + "/", StringComparison.OrdinalIgnoreCase) ||
                                                                              f.Path.Equals(StateFolder, StringComparison.OrdinalIgnoreCase))))
            throw new UpdateException(UpdateFailure.UnsafePath, "The manifest names a file in " + StateFolder);
        if (!repair && state.Hash == verified.ContentHash && state.Version == manifest.Version)
            return new UpdateResult(manifest.Version, true, _bytes, _requests, 0, 0, 0, 0);

        // the size the signed manifest declares is checked before anything is downloaded, and the download is cut at it
        if (indexEntry.Size is < 1 or > ReleaseIndex.MaxBytes) throw new UpdateException(UpdateFailure.IndexRefused, "The index declares a size the format does not allow");
        byte[] indexBytes;
        try
        {
            indexBytes = await _source.GetAsync("index/" + indexEntry.Sha256 + ".idx", indexEntry.Size, ct).ConfigureAwait(false);
        }
        catch (ReleaseFormatException e)
        {
            throw new UpdateException(UpdateFailure.IndexRefused, "The server's answer is not the index: " + e.Message);
        }

        _requests++;
        _bytes += indexBytes.Length;
        if (!indexEntry.Matches(indexBytes)) throw new UpdateException(UpdateFailure.IndexRefused, "The index does not match the manifest");
        ReleaseIndex index;
        try
        {
            index = ReleaseIndex.Parse(indexBytes);
            index.CheckAgainst(manifest.Files);
        }
        catch (ReleaseFormatException e)
        {
            throw new UpdateException(UpdateFailure.IndexRefused, e.Message);
        }

        var wanted = manifest.Files.Where(f => f.Path != ReleaseIndex.ManifestFilePath).ToList();
        var (oldFiles, oldIndex, known) = LoadInstalled();
        if (!known) repair = true; // no record of what is installed: look at every file

        // which files must be built: missing, another size, another hash (repair), or another content than the installed release had
        var todo = new List<ManifestFile>();
        var looked = 0;
        foreach (var f in wanted)
        {
            _options.Progress?.Report(new UpdateProgress("check", looked++, wanted.Count));
            var path = Dest(f.Path);
            var info = new FileInfo(path);
            var same = info.Exists && info.Length == f.Size &&
                       (repair ? await HashMatchesAsync(path, f, ct).ConfigureAwait(false) : oldFiles.TryGetValue(f.Path, out var o) && o.Sha256 == f.Sha256 && o.Size == f.Size);
            if (!same) todo.Add(f);
        }

        var needSpace = todo.Sum(f => f.Size) + (todo.Count == 0 ? 0 : todo.Max(f => f.Size)) + SpaceMargin;
        var free = (_options.FreeSpace ?? DefaultFreeSpace)(_root);
        if (free < needSpace)
            throw new UpdateException(UpdateFailure.NotEnoughSpace, $"Not enough free space: {needSpace >> 20} MiB needed, {free >> 20} MiB free");

        Directory.CreateDirectory(Path.Combine(_staging, "chunks"));
        Directory.CreateDirectory(Path.Combine(_staging, "files"));
        var target = Path.Combine(_staging, "target.txt");
        if (!File.Exists(target) || await File.ReadAllTextAsync(target, ct).ConfigureAwait(false) != verified.ContentHash)
        {
            // staged files belong to one target; staged chunks are named by their content and stay good
            foreach (var f in Directory.GetFiles(Path.Combine(_staging, "files"))) File.Delete(f);
            await File.WriteAllTextAsync(target, verified.ContentHash, ct).ConfigureAwait(false);
        }

        // the chunks the folder already holds (never read from a file that is about to be replaced when repairing)
        var local = new Dictionary<string, (string Path, long Offset)>(StringComparer.Ordinal);
        if (oldIndex is not null)
        {
            var skip = repair ? todo.Select(t => t.Path).ToHashSet(StringComparer.Ordinal) : [];
            foreach (var (path, refs) in oldIndex.Files)
            {
                if (skip.Contains(path) || !File.Exists(Dest(path))) continue;
                long offset = 0;
                foreach (var r in refs)
                {
                    local.TryAdd(oldIndex.Chunks[r].Id, (path, offset));
                    offset += oldIndex.Chunks[r].RawLength;
                }
            }
        }

        var toBuild = todo.Select((f, i) => (File: f, Staged: StagedFile(i, f))).Where(t => !File.Exists(t.Staged)).ToList();
        var uses = new int[index.Chunks.Count];
        foreach (var (f, _) in toBuild)
        {
            foreach (var r in index.Files[f.Path]) uses[r]++;
        }

        var missing = Enumerable.Range(0, uses.Length).Where(r => uses[r] > 0).Where(r => !File.Exists(StagedChunk(index.Chunks[r].Id)) && !local.ContainsKey(index.Chunks[r].Id))
            .Select(r => index.Chunks[r]).ToList();
        await DownloadAsync(index, missing, ct).ConfigureAwait(false);

        await BuildAsync(toBuild, index, local, uses, ct).ConfigureAwait(false);

        // the index is a file of the manifest too: it is the record of which chunks are in the folder
        var moves = todo.Select((f, i) => (Staged: StagedFile(i, f), f.Path)).ToList();
        var indexPath = Dest(ReleaseIndex.ManifestFilePath);
        if (!oldFiles.TryGetValue(ReleaseIndex.ManifestFilePath, out var oldIdx) || oldIdx.Sha256 != indexEntry.Sha256 || !File.Exists(indexPath) ||
            (repair && !await HashMatchesAsync(indexPath, indexEntry, ct).ConfigureAwait(false)))
        {
            var staged = Path.Combine(_staging, "files", "index");
            WriteStaged(staged, indexBytes, true);
            moves.Add((staged, ReleaseIndex.ManifestFilePath));
        }

        var newPaths = manifest.Files.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var newIgnoringCase = manifest.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var deletes = oldFiles.Keys.Where(p => !newPaths.Contains(p)).ToList();
        // a file that the new release only renames by case (Data/x -> data/x) is one file on Windows: its old name must go BEFORE the new one comes in,
        // or the delete would take the new file away; on a case-sensitive disk it is a delete like any other, in the same place
        var renamedByCase = deletes.Where(newIgnoringCase.Contains).ToList();
        deletes = [.. deletes.Except(renamedByCase)];
        WriteStaged(Path.Combine(_staging, "manifest.json"), manifestBytes, true);
        WriteStaged(Path.Combine(_staging, "manifest.json.sig"), signature, true);
        var journal = new StringBuilder();
        foreach (var (staged, path) in moves)
        {
            // the old name goes inside this move, and only while the staged file is still to be moved: finishing the journal again changes nothing
            var old = renamedByCase.FirstOrDefault(o => string.Equals(o, path, StringComparison.OrdinalIgnoreCase));
            journal.Append("M\t").Append(Relative(staged)).Append('\t').Append(path).Append('\t').Append(old).Append('\n');
        }

        foreach (var path in deletes) journal.Append("D\t\t").Append(path).Append('\n');
        var lastSeen = new[] { now, manifest.IssuedAt, state.LastSeen ?? DateTimeOffset.MinValue }.Max();
        journal.Append(CultureInfo.InvariantCulture, $"V\t{manifest.Version}\t{verified.ContentHash}\t{lastSeen:O}\n");
        WriteAtomic(Path.Combine(_state, "pending.txt"), Encoding.UTF8.GetBytes(journal.ToString()));
        // the journal was just written whole: if it cannot be read back, something is wrong with the disk, and success would be a lie
        if (!ApplyPending()) throw new UpdateException(UpdateFailure.DataMismatch, "The journal that was just written cannot be read back");
        return new UpdateResult(manifest.Version, false, _bytes, _requests, moves.Count, deletes.Count + renamedByCase.Count, _chunksDownloaded, _reused);
    }

    // ---- what is installed ----

    private (Dictionary<string, ManifestFile> Files, ReleaseIndex? Index, bool Known) LoadInstalled()
    {
        var files = new Dictionary<string, ManifestFile>(StringComparer.Ordinal);
        var manifestFile = Path.Combine(_state, "manifest.json");
        var signatureFile = Path.Combine(_state, "manifest.json.sig");
        if (!File.Exists(manifestFile) || !File.Exists(signatureFile)) return (files, null, false);
        var bytes = File.ReadAllBytes(manifestFile);
        var signature = File.ReadAllBytes(signatureFile);
        // a stored manifest is a local record: its signature is checked again (by a key we still trust), its expiry is not
        if (!_keys.Any(k => ManifestSigning.Verify(k, bytes, signature))) return (files, null, false);
        ReleaseManifest? stored;
        try
        {
            stored = JsonSerializer.Deserialize<ReleaseManifest>(bytes, Web);
        }
        catch (JsonException)
        {
            return (files, null, false);
        }

        if (stored is null) return (files, null, false);
        foreach (var f in stored.Files) files[f.Path] = f;
        ReleaseIndex? index = null;
        if (files.TryGetValue(ReleaseIndex.ManifestFilePath, out var entry) && File.Exists(Dest(ReleaseIndex.ManifestFilePath)))
        {
            var indexBytes = File.ReadAllBytes(Dest(ReleaseIndex.ManifestFilePath));
            if (entry.Matches(indexBytes))
            {
                try
                {
                    index = ReleaseIndex.Parse(indexBytes);
                }
                catch (ReleaseFormatException)
                {
                    index = null;
                }
            }
        }

        return (files, index, true);
    }

    private (long Version, string? Hash, DateTimeOffset? LastSeen) ReadState()
    {
        var path = Path.Combine(_state, "state.txt");
        if (!File.Exists(path)) return (0, null, null);
        var lines = File.ReadAllLines(path);
        if (lines.Length < 3 || !long.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out var version) ||
            !DateTimeOffset.TryParse(lines[2], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var seen))
            return (0, null, null);
        return (version, lines[1], seen);
    }

    // ---- download ----

    private string StagedChunk(string id) => Path.Combine(_staging, "chunks", id);

    private string StagedFile(int position, ManifestFile f) => Path.Combine(_staging, "files", position.ToString(CultureInfo.InvariantCulture) + "_" + f.Sha256);

    private string Relative(string path) => Path.GetRelativePath(_state, path).Replace('\\', '/');

    /// <summary>One request for each run of chunks that sit near each other in a pack; each chunk is decoded, checked against its id and staged as it arrives</summary>
    private async Task DownloadAsync(ReleaseIndex index, List<Chunk> missing, CancellationToken ct)
    {
        var total = missing.Sum(c => (long)c.StoredLength);
        long done = 0;
        foreach (var byPack in missing.GroupBy(c => c.Pack).OrderBy(g => g.Key))
        {
            var chunks = byPack.OrderBy(c => c.Offset).ToList();
            for (var i = 0; i < chunks.Count;)
            {
                var j = i;
                var end = chunks[i].Offset + chunks[i].StoredLength;
                while (j + 1 < chunks.Count && chunks[j + 1].Offset - end <= MaxGap && chunks[j + 1].Offset + chunks[j + 1].StoredLength - chunks[i].Offset <= MaxRange)
                {
                    j++;
                    end = chunks[j].Offset + chunks[j].StoredLength;
                }

                await FetchRunAsync(index.Packs[byPack.Key], chunks.GetRange(i, j - i + 1), ct).ConfigureAwait(false);
                done += chunks.GetRange(i, j - i + 1).Sum(c => (long)c.StoredLength);
                _options.Progress?.Report(new UpdateProgress("download", done, total));
                i = j + 1;
            }
        }
    }

    private async Task FetchRunAsync(string pack, List<Chunk> run, CancellationToken ct)
    {
        var first = run[0].Offset;
        var last = run[^1].Offset + run[^1].StoredLength - 1;
        _requests++;
        var stream = await _source.OpenRangeAsync("packs/" + pack, first, last, ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var position = first;
            var gap = new byte[MaxGap];
            foreach (var c in run)
            {
                for (var skip = c.Offset - position; skip > 0;)
                {
                    var n = await stream.ReadAsync(gap.AsMemory(0, (int)Math.Min(skip, gap.Length)), ct).ConfigureAwait(false);
                    if (n == 0) throw new EndOfStreamException();
                    skip -= n;
                    _bytes += n;
                }

                var stored = new byte[c.StoredLength];
                try
                {
                    await stream.ReadExactlyAsync(stored, ct).ConfigureAwait(false);
                }
                catch (EndOfStreamException)
                {
                    // the index says this chunk is in the pack, at this offset: a pack that ends before it is not the pack
                    throw new UpdateException(UpdateFailure.DataMismatch, "The pack ends before the chunk the index places in it: " + c.Id[..12]);
                }

                _bytes += c.StoredLength;
                position = c.Offset + c.StoredLength;
                var raw = ChunkCodec.Decode(c, stored) ?? throw new UpdateException(UpdateFailure.DataMismatch, "A chunk from the server is not the chunk the index names: " + c.Id[..12]);
                // not synced: the chunk is checked again when it is read, and a lost one is fetched again
                WriteStaged(StagedChunk(c.Id), raw, false);
                _chunksDownloaded++;
            }

            // exactly what was asked for: more bytes than the range is an answer from a server that does not do what it says
            if (await stream.ReadAsync(gap.AsMemory(0, 1), ct).ConfigureAwait(false) != 0)
                throw new UpdateException(UpdateFailure.DataMismatch, "The server sent more than the range that was asked for");
        }
    }

    // ---- build ----

    /// <summary>
    /// Several files at once: most of the time of a small file is its flush to disk, and flushes that run together cost little more than one.
    /// Each file is still flushed, checked and only then given its staged name, so a cut leaves nothing half done that would be trusted.
    /// </summary>
    private async Task BuildAsync(List<(ManifestFile File, string Staged)> toBuild, ReleaseIndex index, Dictionary<string, (string Path, long Offset)> local,
        int[] uses, CancellationToken ct)
    {
        var total = toBuild.Sum(t => t.File.Size);
        if (total == 0 && toBuild.Count == 0) return;
        long built = 0, reported = 0;
        var gate = new Lock();
        _options.Progress?.Report(new UpdateProgress("build", 0, total));

        // reported under the lock, so that the count never goes back; the total itself is only said when every file is on the disk
        void Wrote(int bytes)
        {
            lock (gate)
            {
                built += bytes;
                var said = Math.Min(built, total - 1);
                if (said - reported < ProgressStep) return;
                reported = said;
                _options.Progress?.Report(new UpdateProgress("build", said, total));
            }
        }

        using var refetch = new SemaphoreSlim(1, 1);
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = _options.BuildWorkers, CancellationToken = ct };
        await Parallel.ForEachAsync(toBuild, parallel, async (t, token) =>
            await BuildFileAsync(t.File, t.Staged, index, local, uses, refetch, Wrote, token).ConfigureAwait(false)).ConfigureAwait(false);
        _options.Progress?.Report(new UpdateProgress("build", total, total));
    }

    private async Task BuildFileAsync(ManifestFile f, string staged, ReleaseIndex index, Dictionary<string, (string Path, long Offset)> local,
        int[] uses, SemaphoreSlim refetch, Action<int> wrote, CancellationToken ct)
    {
        var part = staged + ".part";
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        await using (output.ConfigureAwait(false))
        {
            foreach (var r in index.Files[f.Path])
            {
                var c = index.Chunks[r];
                var raw = ReadStaged(c) ?? ReadLocal(c, local) ?? await RefetchAsync(index, c, refetch, ct).ConfigureAwait(false);
                _options.BeforeWrite?.Invoke(part, raw.Length);
                await output.WriteAsync(raw, ct).ConfigureAwait(false);
                hash.AppendData(raw);
                wrote(raw.Length);
                if (Interlocked.Decrement(ref uses[r]) == 0) File.Delete(StagedChunk(c.Id)); // the last file that needed it: give the disk back
            }

            FlushToDisk(output);
        }

        if (new FileInfo(part).Length != f.Size || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(f.Sha256)))
        {
            File.Delete(part);
            throw new UpdateException(UpdateFailure.DataMismatch, "The file built does not match the manifest: " + f.Path);
        }

        File.Move(part, staged, true);
    }

    private byte[]? ReadStaged(Chunk c)
    {
        var path = StagedChunk(c.Id);
        if (!File.Exists(path)) return null;
        var bytes = File.ReadAllBytes(path);
        return ChunkCodec.IsChunk(c, bytes) ? bytes : null;
    }

    private byte[]? ReadLocal(Chunk c, Dictionary<string, (string Path, long Offset)> local)
    {
        if (!local.TryGetValue(c.Id, out var at)) return null;
        try
        {
            using var handle = File.OpenHandle(Dest(at.Path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[c.RawLength];
            if (RandomAccess.Read(handle, bytes, at.Offset) != bytes.Length || !ChunkCodec.IsChunk(c, bytes)) return null;
            Interlocked.Add(ref _reused, bytes.Length);
            return bytes;
        }
        catch (IOException)
        {
            return null;
        }
    }

    // a chunk we counted on (the file changed on disk meanwhile) comes from the server after all; one at a time, as two files may want the same one
    private async Task<byte[]> RefetchAsync(ReleaseIndex index, Chunk c, SemaphoreSlim one, CancellationToken ct)
    {
        await one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (ReadStaged(c) is { } there) return there;
            await FetchRunAsync(index.Packs[c.Pack], [c], ct).ConfigureAwait(false);
            return ReadStaged(c) ?? throw new UpdateException(UpdateFailure.DataMismatch, "A chunk is missing after it was fetched");
        }
        finally
        {
            one.Release();
        }
    }

    // ---- commit ----

    /// <summary>Does what the journal says, step by step and in a way that can be done again: after a cut, the next run calls this first</summary>
    /// <returns>false if the journal was damaged and was dropped (the update begins again on the next run)</returns>
    private bool ApplyPending(string phase = "replace")
    {
        var journal = Path.Combine(_state, "pending.txt");
        var records = ReadJournal(journal);
        if (records is null)
        {
            // a journal that cannot be read (a cut while it was written, a disk fault) would fail every run for ever: the files it speaks of are
            // whole or not, and the installed record is unchanged, so beginning again from the record is always right
            File.Delete(journal);
            if (Directory.Exists(_staging)) Directory.Delete(_staging, true);
            return false;
        }

        string version = "0", hash = "", seen = "";
        var moved = 0;
        var steps = 0;
        var toMove = records.Count(r => r[0] == "M");
        foreach (var f in records)
        {
            if (f[0] == "M")
            {
                var staged = Path.GetFullPath(Path.Combine(_state, f[1]));
                if (File.Exists(staged))
                {
                    Retry(() =>
                    {
                        // the check for a link that leads out is made again right before the move, not only when the journal was written
                        var dest = Dest(f[2]);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        if (f.Length > 3 && f[3].Length > 0 && Dest(f[3]) is var renamed && File.Exists(renamed)) File.Delete(renamed); // Data/x before data/x
                        File.Move(staged, dest, true);
                    });
                }
                else if (!File.Exists(Dest(f[2])))
                {
                    throw new UpdateException(UpdateFailure.DataMismatch, "The journal names a file that is nowhere: " + f[2]);
                }

                moved++;
                _options.AfterMove?.Invoke(moved);
                _options.Progress?.Report(new UpdateProgress(phase, moved, toMove));
                _options.AfterStep?.Invoke(++steps);
            }
            else if (f[0] == "D")
            {
                Retry(() =>
                {
                    var dest = Dest(f[2]);
                    if (File.Exists(dest)) File.Delete(dest);
                });
                _options.AfterStep?.Invoke(++steps);
            }
            else
            {
                (version, hash, seen) = (f[1], f[2], f[3]);
            }
        }

        // the record of what is installed is written last: until then, the next run finishes this commit again. Every step may already have been
        // done by a run that was cut, so each is done only if it is still to do
        foreach (var name in new[] { "manifest.json", "manifest.json.sig" })
        {
            var staged = Path.Combine(_staging, name);
            if (File.Exists(staged)) Retry(() => File.Move(staged, Path.Combine(_state, name), true));
            else if (!File.Exists(Path.Combine(_state, name))) throw new UpdateException(UpdateFailure.DataMismatch, "The journal's record of the release is nowhere: " + name);
            _options.AfterStep?.Invoke(++steps);
        }

        WriteAtomic(Path.Combine(_state, "state.txt"), Encoding.UTF8.GetBytes($"{version}\n{hash}\n{seen}\n"));
        _options.AfterStep?.Invoke(++steps);
        File.Delete(journal);
        _options.AfterStep?.Invoke(++steps);
        if (Directory.Exists(_staging)) Directory.Delete(_staging, true);
        _options.AfterStep?.Invoke(++steps);
        return true;
    }

    /// <summary>The records of a journal, or null if it is not exactly what this updater writes: M (staged file, path, optional old name), D, and one V at the end</summary>
    private List<string[]>? ReadJournal(string journal)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(journal, new UTF8Encoding(false, true));
        }
        catch (Exception e) when (e is ArgumentException or DecoderFallbackException)
        {
            return null;
        }

        var records = new List<string[]>();
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            var ok = f[0] switch
            {
                "M" => f.Length is 3 or 4 && f[1].StartsWith("staging/", StringComparison.Ordinal) && ManifestPath.IsSafe(f[1]) && ManifestPath.IsSafe(f[2]) &&
                       (f.Length == 3 || f[3].Length == 0 || ManifestPath.IsSafe(f[3])) &&
                       Path.GetFullPath(Path.Combine(_state, f[1])).StartsWith(_staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                "D" => f.Length == 3 && f[1].Length == 0 && ManifestPath.IsSafe(f[2]),
                "V" => f.Length == 4 && long.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out _) && f[2].Length > 0 &&
                       DateTimeOffset.TryParse(f[3], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _),
                _ => false,
            };
            if (!ok) return null;
            records.Add(f);
        }

        return records.Count > 0 && records[^1][0] == "V" && records.Count(r => r[0] == "V") == 1 ? records : null;
    }

    /// <summary>An antivirus or the game may hold a file for a moment: try again for a few seconds before giving up</summary>
    private void Retry(Action action)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (i < _options.ReplaceTries && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(_options.ReplaceDelay);
            }
        }
    }

    // ---- files ----

    private void WriteStaged(string path, byte[] data, bool sync)
    {
        _options.BeforeWrite?.Invoke(path, data.Length);
        var temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(data);
            if (sync) file.Flush(true);
        }

        File.Move(temporary, path, true);
    }

    private static void FlushToDisk(FileStream file) => file.Flush(true);

    private static void WriteAtomic(string path, byte[] data)
    {
        var temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(data);
            file.Flush(true);
        }

        File.Move(temporary, path, true);
    }

    /// <summary>
    /// A path inside the folder, or an exception. The manifest reader refused ".." and the like already; this also refuses a link that is already in
    /// the folder (a junction or a symbolic link) and leads out of it, which no manifest could show.
    /// </summary>
    private string Dest(string relative)
    {
        if (!ManifestPath.IsSafe(relative)) throw new UpdateException(UpdateFailure.UnsafePath, "Path not allowed: " + relative);
        var full = new ManifestFile(relative, new string('0', 64), 0).Resolve(_root);
        var current = _root;
        foreach (var segment in Path.GetRelativePath(_root, full).Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if ((File.Exists(current) || Directory.Exists(current)) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new UpdateException(UpdateFailure.UnsafePath, "A link in the folder leads out of it: " + relative);
        }

        return full;
    }

    private static async Task<bool> HashMatchesAsync(string path, ManifestFile f, CancellationToken ct)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, true);
        await using (stream.ConfigureAwait(false))
        {
            return await f.MatchesAsync(stream, ct).ConfigureAwait(false);
        }
    }

    private static long DefaultFreeSpace(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return long.MaxValue; // unknown: let the write fail with a disk-full error if it must
        }
    }
}
