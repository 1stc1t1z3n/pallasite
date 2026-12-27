# ADR-009 — Release packs: chunks by content, an index the manifest covers

Status: **accepted** (December 2026). Continues [ADR-006](ADR-006-signed-manifest.md), whose "Open" list names partial transfer of the files.
This ADR is the format, the writer and the reader side a patcher uses (`ReleaseUpdater`: resume, journal, atomic replace).

## Problem

A release of a game client can be thousands of files and gigabytes. The manifest of ADR-006 lists every file with its hash, which is enough
to know *what* to have but not to download *less*: with loose files, a change of one byte costs the whole file, a first install costs
thousands of requests, and a few big archives cost a whole archive for any change. The files must also still end up as plain files in
the installed folder (the game reads them directly), and nothing about the transfer may weaken what ADR-006 gives: trust comes from
the signature, not from the channel.

## Decision

### 1. Install loose, transfer in chunks

The installed folder is the folder that was released: ordinary files. The transfer is different: each file is cut into **chunks by
content**, each chunk is compressed on its own, and the chunks are stored in a few **pack** files. A patcher fetches the chunks it does not
have (it can read the chunks it has from the files it already installed) with HTTP `Range` requests.

### 2. Chunks

- A gear hash over the last 64 bytes decides the boundaries, so an insertion or a deletion moves only the boundaries near it.
  The table (xorshift64 from the seed `0x9E3779B97F4A7C15`) and the rule are part of the format: `ContentChunker` is the reference.
- The average size is a power of two from 4 KiB to 1 MiB, recorded in the index (64 KiB is the default). A chunk is between average/4 and
  average*4 bytes, and never above 4 MiB.
- The **id** of a chunk is the SHA-256 of its decoded bytes, lower-case hex. Equal chunks, in any file or release, are stored once.
- Compression is zstd from the platform (`System.IO.Compression.ZstandardEncoder`, no package). A chunk is stored compressed only if
  that saves more than 5 %; otherwise as is. The level is a writer choice, not part of the format (readers do not care).
- **How the files are cut is the writer's business, not the reader's contract.** A reader never recomputes the cut: it takes the index as it is
  and checks each chunk against its id and each file against the manifest. A writer may change the hash table, the rule or the sizes (the
  average is in the index) without a new format number; `ContentChunker` is the reference only for writers that want the same chunks, and so the
  same savings between releases.
- A zstd frame may declare a window of at most 2^22 bytes (the size of the largest chunk): a frame cut from a chunk never needs more, and a reader
  refuses a frame that asks for more instead of allocating it.

### 3. Packs

- A pack is the concatenation of stored chunks, about 32 MiB each. It is named by the SHA-256 of its bytes: `packs/<64 hex>.pack`.
  A name is never a path, and a changed pack is a different name.
- A new release stores only the chunks the previous release did not have. Its index may point into packs of earlier releases, so the
  server keeps the packs of every release it still serves (clean-up of old packs is the operator's job and is safe once no served index names them).

### 4. The index

`index/<sha256 of the index>.idx`, UTF-8 text, `\n` line ends, in exactly one form:

```
PALLASITE-INDEX 1 <average chunk size>
P <pack name>                                         one per pack, in order
C <id> <pack> <offset> <stored> <raw> <0|1>           one per chunk; 1 = zstd
F <manifest path><TAB><chunk number>,<chunk number>…  one per file, paths in ordinal order; an empty file has no chunks
```

Records come in the order P, C, F. **The index is a file of the manifest**, at `_release/index.idx`, with its size and hash:
signing the manifest covers the index, and through the index every chunk, without a change to the manifest format. The path
`_release/` is reserved (the packer refuses a source folder that has it).

A reader refuses: more than 32 MiB (about 300,000 chunks: 19 GB at 64 KiB, and a size above that in the signed manifest is refused before the download), a chunk count above 300,000, a file of more than 2^20 chunks (1 GiB cut as finely as the format allows), any line the format does not define, a pack name that is not 64 lower-case
hex digits and `.pack`, a pack number or a chunk number out of range, a repeated chunk id or file, a chunk no file uses, a decoded size above 4 MiB,
a compressed chunk that is not smaller than its decoded size (or an uncompressed one with a different stored size), a path the manifest
would refuse, and **anything that is not the one form the writer produces** (spaces, tabs, leading zeros, order, a `\r`), which is checked line by line while it is read, so that reading an index never holds more than the records it keeps. With the
manifest in hand it also checks that the index and the manifest list the same files and that each file's chunks add up to its size.

### 5. What the reader trusts

Nothing it did not verify: the index is checked against the hash the signed manifest gives; each chunk against its own id after decoding; each file against the
manifest after it is put together. The buffer for a decoded chunk has the length the (capped) index declares, so a small input cannot be
made to expand into a large one; zstd that decodes to another length is refused.

### 6. Reproducibility

The same folder and options give the same packs, the same index and the same chunk ids on any machine: files are taken in ordinal path order, chunks
in file order, and a pack is closed when it passes its size. The manifest differs only in its dates (`--issued-at` fixes them for a repeatable run).
Same zstd, same bytes: a different platform zstd version may compress differently (the packs then have other names but decode to the same
chunks), so a build that must be bit-for-bit repeatable pins the .NET SDK, as `global.json` already does.

### 7. Where it lives

- Library `Pallasite.Release` (`net11.0` only: the zstd comes with the platform; `Pallasite.Protocol` also targets `net10.0`, which has none).
  It holds the chunker, the index (format, parser, checks), the chunk decoder and the writer. It depends on the manifest types of `Pallasite.Protocol`.
- The writer is a command of the existing tool: `pallasite-manifest pack`. One tool for the whole release step (pack, sign, verify) and one
  place for an operator to look. The packer never reads a private key: signing stays the separate, offline `sign`.
- Any game or launcher can use the library or the format; nothing in either names a game.

### 8. The updater

`ReleaseUpdater` follows ADR-006's client rules and adds the transfer. Order: manifest (signature first) -> index (hash from the manifest) -> chunks -> files built
beside the folder and checked -> journal -> moves. Properties the format relies on:

- **Nothing is installed before everything is verified.** A refusal, a failed hash or a cut leaves the installed files as they were; what was fetched is kept (chunks are named by content, so they are good for any later target).
- **A commit that is cut is finished, not undone.** The journal lists the moves; each move is done again safely; the record of what is installed (manifest, state) is written last.
- **Paths**: the manifest reader refuses `..` and the like; the updater also refuses a link already in the folder that leads out of it, a journal that names anything outside its own staging area, and any manifest path under `_release/` other than the index.
- **Transport**: HTTPS (HTTP only on loopback), no redirects, no proxy, no automatic decompression; a ranged answer must be a 206 of exactly the length asked.
- **Downgrade and clock**: the version and the hash of the last manifest taken into use, and the latest date seen, are kept; an older version, the same version with other content, and a clock behind the last date are refused.
- **Space**: the free space is checked before fetching (the files to build plus the largest, plus a margin); a disk-full error while writing stops the update cleanly and is reported as such.
- **One at a time**: a lock file in `_release/` keeps two updates of one folder from running together.

## Alternatives

- **Loose files over HTTP, compressed one by one**: the simplest; measured against chunks on a real 1.8 GB tree, chunks were 6 % smaller for a first install and
  about 20 % smaller for an update, with 30 times fewer requests. Both stay possible: a release without an index is still a valid manifest.
- **A few large archives**: any change costs the archive, and the installed game would need an archive reader.
- **A binary diff between versions (bsdiff and similar)**: one diff per pair of versions, and the client must have the exact previous version.
  Chunks work from any earlier version, or none.
- **An index in the manifest itself**: the manifest is capped at 16 MiB and is downloaded often; a file of the manifest keeps it small.
- **A library such as casync/desync, Velopack or butler**: good designs, other formats and languages. The signed manifest already carries
  the trust, so the dependency would add a second one.

## Consequences

- A release is a folder of `packs/`, `index/`, `manifest.json`, `manifest.json.sig`; upload in that order, so a manifest never names a file that is not there.
- The index grows with the number of chunks (about 110 bytes per chunk: 2.7 MB for 25 000 chunks); a patcher downloads one per release.
- Packing does not protect the content: the installed files are plain files.

## Open

- A per-file priority (what a client needs to start, and what can come later) in the index.
- Files above 1 GiB (the packer reads a file whole; a streaming chunker lifts the limit).
- Cleaning of unused packs on the server.
- Parallel downloads, and a priority order, which belong to the launcher.
