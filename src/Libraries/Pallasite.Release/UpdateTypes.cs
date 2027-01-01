using System.Runtime.CompilerServices;
using Pallasite.Networking.Manifest;

[assembly: InternalsVisibleTo("Release.Tests")]

namespace Pallasite.Release;

public enum UpdateFailure
{
    /// <summary>The manifest was refused (signature, validity, version, paths): see <see cref="UpdateException.ManifestError"/></summary>
    ManifestRefused,
    /// <summary>The index does not match the manifest, or is not a valid index</summary>
    IndexRefused,
    /// <summary>A chunk or a file is not what its hash says; the folder was not changed</summary>
    DataMismatch,
    /// <summary>A path would leave the folder, or touch the updater's own folder, or a link in the folder leads out of it</summary>
    UnsafePath,
    NotEnoughSpace,
    /// <summary>The clock is behind the last time the updater ran: an expired manifest could look valid</summary>
    ClockBehind,
    /// <summary>Another update of the same folder is running</summary>
    Busy,
    /// <summary>The updater was started with raised rights (administrator, root): it needs none, and refuses to run with them</summary>
    ElevatedRights,
    /// <summary>The folder cannot be written (a permission, a read-only disk, a name the system refuses): not the same as another update running</summary>
    CannotWrite,
}

/// <summary>An update that was refused or could not finish. Whatever it is, the installed files are the version they were, or the new one: never a mix that was not announced</summary>
public sealed class UpdateException : Exception
{
    public UpdateFailure Failure { get; }
    public ManifestError? ManifestError { get; }

    public UpdateException(UpdateFailure failure, string message, ManifestError? manifestError = null) : base(message)
    {
        Failure = failure;
        ManifestError = manifestError;
    }

    public UpdateException()
    {
    }

    public UpdateException(string message) : base(message)
    {
    }

    public UpdateException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// Where an update is. <c>Phase</c> is "check" (the manifest, the index and the files on disk: Done of Total files, Total 0 while it is not known),
/// "download" (bytes of packs), "build" (the changed files put together from their
/// chunks: Done of Total bytes, equal only when all are on the disk), "replace" (files moved into place: Done of Total) or "finish" (a commit that an earlier run left half done is being
/// finished first: the same kind of count as "replace", before the check begins, so that a bar does not go back)
/// </summary>
public sealed record UpdateProgress(string Phase, long Done, long Total);

/// <summary>
/// What a folder holds now, read from the record the updater keeps (no network). It vouches for the RECORD of the release (a manifest signed by a trusted key
/// that has not expired, read with a clock that is not behind the last run), not for the files on the disk: only an update with repair looks at those.
/// <c>Error</c> is None when the signed manifest still holds; <c>ClockBehind</c> is true when the clock stands before the last time the folder was updated
/// (an expired manifest could look valid); <c>Busy</c> is true when another update of the folder is running (ask again in a little while). <c>Holds</c> is all three together.
/// A record that cannot be read is answered as not vouched for ("Malformed"), never as an exception
/// </summary>
public sealed record InstalledRelease(long Version, DateTimeOffset? ExpiresAt, Pallasite.Networking.Manifest.ManifestError Error, bool ClockBehind = false, bool Busy = false)
{
    /// <summary>The record vouches for the release: trusted signature, not expired, not older than the one stored, a clock that is not behind, and no update running now</summary>
    public bool Holds => Error == Pallasite.Networking.Manifest.ManifestError.None && !ClockBehind && !Busy;
}

public sealed record UpdateResult(long Version, bool UpToDate, long BytesDownloaded, int Requests, int FilesWritten, int FilesDeleted, int ChunksDownloaded, long BytesReusedFromDisk);

/// <summary>Settings of <see cref="ReleaseUpdater"/>; every one has a sensible default</summary>
public sealed class UpdaterOptions
{
    /// <summary>Transient failures (I/O, HTTP) are retried this many times, each round only fetching what is still missing</summary>
    public int Retries { get; init; } = 3;

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>A file held by another program (an antivirus, the game) is tried again this many times before the update gives up (it can be run again)</summary>
    public int ReplaceTries { get; init; } = 8;

    public TimeSpan ReplaceDelay { get; init; } = TimeSpan.FromMilliseconds(250);
    public TimeProvider Clock { get; init; } = TimeProvider.System;
    public IProgress<UpdateProgress>? Progress { get; init; }

    /// <summary>Files built at the same time; more than a handful gains nothing on one disk</summary>
    public int BuildWorkers { get; init; } = Math.Clamp(Environment.ProcessorCount, 1, 8);

    /// <summary>Free bytes on the folder's volume; the default asks the system. A test passes its own</summary>
    public Func<string, long>? FreeSpace { get; init; }

    /// <summary>Test seams: called before each write to the staging area (can throw a disk-full error) and after each file is moved into place</summary>
    internal Action<string, long>? BeforeWrite { get; init; }

    internal Action<int>? AfterMove { get; init; }

    /// <summary>For tests: called after each step of finishing a journal (each move, each delete, the record, the state, the journal, the staging area), with its number</summary>
    internal Action<int>? AfterStep { get; init; }

    /// <summary>Test seam: whether the process has raised rights. By default the platform's answer (an elevated token on Windows, root elsewhere)</summary>
    internal Func<bool>? IsPrivileged { get; init; }
}
