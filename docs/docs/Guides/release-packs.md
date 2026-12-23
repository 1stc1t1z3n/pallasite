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

## Same folder, same bytes

The same folder with the same options gives the same packs and the same index, so a release can be rebuilt and compared. The manifest holds dates, so it differs between runs unless
you pass the same `--issued-at`. Pin the .NET SDK (`global.json`) when you need it bit for bit: the zstd comes with the platform.

## Limits

- A file above 1 GiB is refused (the packer reads a file whole).
- Links and a folder named `_release` in the source are refused; so is any path the manifest would refuse.
- The release folder cannot be inside the source folder.

## For a patcher

Use `Pallasite.Release`: `ReleaseIndex.Parse` checks the index, `ReleaseIndex.CheckAgainst` checks it against the verified manifest, and `ChunkCodec.Decode`
turns the bytes of a chunk into the chunk and refuses anything that is not it. Verify the manifest first (`ManifestSigning.TryOpen`), take the index hash from it, and check every
downloaded byte against a hash it gave.
