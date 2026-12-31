# Pallasite

Pallasite is a server engine specifically for Metin2, written in C# on .NET 11.

It speaks the protocol of the original Metin2 client and is meant for two groups: people who run a private Metin2
server, and developers who want to extend one without depending on the old C++ code.

The name: a pallasite is a rare stony-iron meteorite with gems inside, a nod to the metin stones.

> **Early development: pre-releases only.** Pallasite is an independent project. It is not affiliated with Webzen or
> Gameforge. Metin2 and its art belong to their owners. This repository contains no game assets and no code of the
> original server; you need a client and game data of your own.

## What the server has

- **Accounts and characters:** login, character creation, selection and deletion, one live session per account, channels
  and warps between maps and game servers.
- **Characters and combat:** the four classes, attacks, archery, skills and affects, PvP modes and duels, alignment, the
  horse up to level 21, polymorph.
- **Items:** inventory, storage, bonuses and stones, upgrading from +0 to +9, sashes and costumes, potions, drops.
- **Life skills:** fishing, mining, potion brewing, the Alchemist.
- **Social:** trades, NPC and private shops, parties, friends, whispers, marriage with its wedding, guilds with skills,
  land, marks and wars.
- **Quests:** text files in the server's own [quest language](docs/guide/guides/writing-quests.md), read at the start,
  and a few built into the server. Only a few quest files ship.
- **Off by default:** the Lycan, belts, the kingdom war, arenas, the party finder and the player market.
- **Dungeons:** the engine; no dungeon file ships.
- **Operation:** GM commands with a log, sanctions, OpenTelemetry metrics, a management API (off by default), and MySQL,
  PostgreSQL or SQLite.

Not there: the classic dungeons, offline shops, pets, the mount costume, Dragon Soul stones and most quest content. The
[parity list](docs/project/classic-parity.md) says rule by rule what is like the classic game, and the
[backlog](docs/project/BACKLOG.md) what is left.

Much of this is tested with headless bots only, not yet with the graphical client.

## How it works

- One thread changes the world; the network only queues packets
  ([ADR-001](docs/decisions/ADR-001-execution-model.md)).
- Saves go through a background queue, in order. A trade is written for both players or for neither
  ([ADR-003](docs/decisions/ADR-003-write-behind.md)).
- Each move of an item or of yang is recorded with its origin, destination and reason
  ([item history](docs/design/items/item-history.md)).
- Movement, attack range and speed, cooldowns, prices and quantities are checked on the server, and packets are limited
  per connection.
- The original client connects as it is. A negotiated cipher for clients that support it is off by default
  ([ADR-005](docs/decisions/ADR-005-negotiated-cipher.md)).
- A tool signs the [manifest](docs/guide/guides/release-manifest.md) of a release.
- Player texts are in Portuguese and English; each account keeps its language.

Measurements are in [docs/reports](docs/reports).

## Run a server

No programming and no .NET install needed: take the download for Windows or Linux (x64) from the
[Releases page](https://github.com/1stc1t1z3n/pallasite/releases), unpack it and follow `START-HERE.md`
(Portuguese: `START-HERE.pt-PT.md`). No game data and no client are included. The same instructions:
[START-HERE](.github/release/START-HERE.md), [START-HERE.pt-PT](.github/release/START-HERE.pt-PT.md).

With Docker, one container holds the whole server: [Docker](docs/guide/getting-started/docker.md).

## Quick start for developers

You need the [.NET SDK 11](https://dotnet.microsoft.com/download) (the exact version is in
[src/global.json](src/global.json)). Docker is only needed for Aspire and for the tests that use a real database or
cache.

```bash
git clone https://github.com/1stc1t1z3n/pallasite.git
cd pallasite/src
dotnet build Pallasite.slnx -warnaserror
dotnet run --project Executables/Single     # auth and game in one process, SQLite, in-memory cache
```

`Single` listens on port 11002 (auth) and 13001 (game), on this computer only. `dotnet run` uses the `Development` environment, where the
account `admin` / `admin` exists; outside `Development` that password is disabled.

The server starts without game data and warns about each main file that is missing, but there is nothing to play: at the
least it needs `item_proto`, `mob_proto` and `atlasinfo.txt` in `src/Executables/Single/data`. The
[configuration](docs/guide/configuration/index.md) lists the files and the
[user guide](docs/guide/getting-started/user.md) has the rest of the setup.

Other commands, also from `src/`:

```bash
dotnet run Executables/AppHost/apphost.cs               # Aspire: MySQL, Valkey, auth and game (needs Docker)
dotnet test --solution Pallasite.slnx       # all tests (some need Docker)
dotnet test --project Tests/E2E             # only the scenarios with bots (no Docker)
```

## Structure

| Path | What it has |
|---|---|
| `src/Executables` | `Auth`, `Game`, `Single` (both in one process) and `DocsGenerator` (packet and command pages) |
| `src/Libraries` | `Game.Server`, `Auth.Server`, `Game.Commands`, `Management` (the management API), `Pallasite.Protocol` (packets, cipher, manifest) and its source generator |
| `src/Features` | Optional features, each in its own project and off by default ([how to write one](docs/guide/guides/features.md)) |
| `src/Libraries/Core`, `src/Libraries/CorePluginAPI` | Networking and hosting; the public interfaces of the game |
| `src/Data` | Database access, migrations and caching |
| `src/Tools` | Headless client, load test and the manifest tool |
| `src/Tests` | Unit, database and end-to-end tests |
| `src/Tests/Game.Benchmarks` | Benchmarks |
| `src/Executables/AppHost`, `src/Libraries/ServiceDefaults` | Aspire host and shared telemetry setup |
| `content` | Quest files and examples |
| `docs` | Documentation; the site is built from `docs/guide` by `docs/site` |
| `tools` | Balance models (`analysis`) and the editor support for quests (`vscode-quests`) |

## Documentation

[docs/README.md](docs/README.md) has it by reader: run a server, change the engine, write content, follow the project.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). For vulnerabilities, see [SECURITY.md](SECURITY.md).

## License

[Mozilla Public License 2.0](LICENSE).

## Credits

Pallasite is based on [Quantum Core X](https://github.com/MeikelLP/quantum-core-x) by
[MeikelLP](https://github.com/MeikelLP) and its contributors, itself a fork of
[QuantumCore C#](https://gitlab.com/quantum-core/core-dotnet/). [open-mt2](https://github.com/willianmarquess/open-mt2)
was used as a reference for security test ideas.

Contributors of Quantum Core X, the original project (from its [.all-contributorsrc](.all-contributorsrc)):
[Meikel Philipp](https://github.com/MeikelLP), [Jafah](https://github.com/Jafah),
[uutkukorkmaz](https://github.com/uutkukorkmaz), [Merlin](https://github.com/FatalMerlin),
[Arves100](https://github.com/arves100), [Lynx](https://github.com/NoFr1ends),
[Arichikurumo](https://github.com/Arichikurumo), [Andrei Onoie](https://github.com/andreionoie) and
[efehanbirinci6155](https://github.com/efehanbirinci6155).
