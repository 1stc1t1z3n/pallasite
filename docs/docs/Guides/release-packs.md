# Release packs

`pallasite-manifest pack` makes a release for a patcher: the files of a folder cut into chunks by content, compressed with zstd, stored
in a few pack files, with an index that the signed manifest covers (ADR-009). A first install fetches everything once; an update fetches only
the chunks that are new, and an interrupted download continues where it stopped.

The installed game is still a folder of ordinary files. Packing is about the transfer, not about protecting the files.

## Make a release

```bash
cd src
dotnet run --project Tools/Pallasite.Manifest -- pack <folder> --out <release-folder> --version 1 --valid-days 14
dotnet run --project Tools/Pallasite.Manifest -- sign <release-folder>/manifest.json --key <private-file>
dotnet run --project Tools/Pallasite.Manifest -- verify <release-folder>/manifest.json --key <public-file> --folder <folder>
```

| Option | Meaning |
|---|---|
| `--version N`, `--valid-days D` | As for `create`: the version only goes up, the validity is 14 days at most |
| `--previous <release-folder>` | The release before this one: its chunks are not stored again. Without it, everything is stored |
| `--average 65536` | Average chunk size, a power of two from 4096 to 1048576. Smaller chunks mean smaller updates for small edits and a bigger index |
| `--issued-at <date>` | Fixes the manifest's issue date, so two runs give the same bytes (see below) |
| `--realms`, `--next-key` | As for `create` |

The release folder has:

```
packs/<sha256>.pack     the chunks; only the new ones in each release
index/<sha256>.idx      the index (a file of the manifest, at _release/index.idx)
manifest.json           written last
manifest.json.sig       written by `sign`; `pack` never touches a key and removes an old signature
```

## Publish

Upload `packs/` and `index/` first, then `manifest.json`, then `manifest.json.sig`. Keep the packs of every release you still serve:
a new index points into the packs of the earlier ones. Everything is static files (see [Signed release manifest](release-manifest.md#serving));
the server needs to answer `Range` requests, which nginx, Caddy and object storage do.

Renew the manifest before it expires (14 days at most) with a higher `--version` and `--previous` set to the current release folder:
nothing new is stored, only a new manifest and, if the index changed, the index.

## Progress and the offline start

`UpdaterOptions.Progress` gets `UpdateProgress` in four phases: `finish` (a commit that an earlier run left half done is finished first: files moved, of the total), `check` (files looked at, of the total; the total is 0 until the manifest is read), `download` (bytes of packs, of the total) and `replace` (files moved into place, of the total). `ReleaseUpdater.ReadInstalled()` says what the folder holds without the network: the version, and whether the stored manifest still holds (trusted signature, not expired). A launcher lets the player start the installed game while offline only when `Holds` is true. It vouches for the record of the release (a signed manifest that is not expired, not older than the one stored, read with a clock that is not behind the last run, no update running), not for the files on the disk: a file that the player deleted or changed is found only by an update with repair.

## Where the game goes

The updater needs no administrator rights and refuses to run with them (a link in the folder that changes between two steps could only matter to a process that can write anywhere). So the game goes into a folder that the player can write to, such as `%LOCALAPPDATA%\Programs\<name>`, not `Program Files`. A launcher proposes such a folder and, if it is started with raised rights, tells the player to start it again the usual way.

## Same folder, same bytes

The same folder with the same options gives the same packs and the same index, so a release can be rebuilt and compared. The manifest holds dates, so it differs between runs unless
you pass the same `--issued-at`. Pin the .NET SDK (`global.json`) when you need it bit for bit: the zstd comes with the platform.

## Limits

- A file above 1 GiB is refused (the packer reads a file whole).
- Links and a folder named `_release` in the source are refused; so is any path the manifest would refuse, and two paths that differ only in upper and lower case (one file on Windows), in `pack` and in `create`. A run that was cut leaves `*.tmp` files in the release folder; the next `pack` into it deletes them first.
- The release folder cannot be inside the source folder.

## Updating a folder

`ReleaseUpdater` (in `Pallasite.Release`) brings an installed folder to a release. It needs the public signing key(s) the patcher was built with and a source of files:
`HttpReleaseSource` (HTTPS; plain HTTP only on a loopback address; no redirects) or your own `IReleaseSource`.

```csharp
using var source = new HttpReleaseSource(new Uri("https://updates.example.org/release/"));
using var key = ManifestSigning.ImportPublicKey(publicKeyBase64);
var updater = new ReleaseUpdater(installFolder, source, [key], new UpdaterOptions { Progress = progress });
UpdateResult result = await updater.UpdateAsync();          // or UpdateAsync(repair: true): hash everything, rebuild what is wrong
```

What it does, in this order (a refusal at any step leaves the installed files as they were):

1. Downloads `manifest.json` and its signature and opens them with `ManifestSigning.TryOpen`: signature first, then validity, the version that only goes up, paths. It also refuses a clock set back behind the last update.
2. Downloads the index named in the manifest and checks its hash, its form and that it describes exactly the manifest's files.
3. Decides which files must be built: those that are missing, or that the installed release did not have with the same hash (with `repair`, those whose bytes are wrong).
4. Checks the free space, then fetches the chunks it does not hold, with `Range` requests, one request for each run of nearby chunks. Chunks it already has are read from the installed files (checked against their id). Every fetched chunk is checked against its id and kept in `_release/staging`. A range must be answered with exactly the bytes asked for (the `Content-Range` is checked, and a pack that ends before a chunk the index places in it is refused), and a frame that declares a window above 2^22 is refused.
5. Builds each changed file beside the folder and checks it against the manifest.
6. Writes a journal, then moves the files into place (replacing, with a few retries if another program holds one) and deletes what the new release no longer has. The record of what is installed is written last.

A failure at any point keeps what was fetched: run `UpdateAsync` again and it continues. A power cut during step 6 is finished by the next run before anything else, without
downloading. Failures are `UpdateException` with an `UpdateFailure` (`ManifestRefused`, `IndexRefused`, `DataMismatch`, `UnsafePath`, `NotEnoughSpace`, `ClockBehind`, `Busy`). I/O and HTTP errors are retried
(`UpdaterOptions.Retries`) before they surface.

Things to know:

- The updater keeps its state in `_release/` inside the folder (the installed manifest, the index, a journal, the staging area, a lock so two updates of one folder cannot run at once). A manifest that names a file there is refused.
- It writes only inside the folder, so it needs no administrator rights; the folder can be in the user's own profile. It refuses a path that leaves the folder and a link (junction or symbolic link) already in the folder that leads out of it.
- Nothing runs from the downloaded data. Closing the program the files belong to (the game) is the caller's job: a file that stays held after the retries makes the update fail and it can be run again.
- Without `repair`, a file the installed release already had is trusted by its record, not read again. Run `repair` after a crash or when a file looks wrong.
- Not here (a launcher adds them): news, the realm's state, updating the launcher itself, a user interface, parallel downloads and a priority order for the files.
