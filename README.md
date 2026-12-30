# Pallasite

Pallasite is a server engine specifically for Metin2, written in C# on .NET 11.

It speaks the protocol of the original Metin2 client and is meant for two groups: people who run a private Metin2
server, and developers who want to extend one without depending on the old C++ code.

The name: a pallasite is a rare stony-iron meteorite with gems inside, a nod to the metin stones.

> **Early development: pre-releases only.** Pallasite is an independent project. It is not affiliated with Webzen or
> Gameforge. Metin2 and its art belong to their owners. This repository contains no game assets and no code of the
> original server; you need a client and game data of your own.

## What works today

- **Accounts and characters:** login, character creation, selection and deletion, one live session per account, warps
  between maps and between game servers.
- **Combat:** normal attacks, archery, attack and support skills, affects, critical and penetrating hits, elements,
  poison, stun and slow, PvP duels, alignment and safe zones.
- **Items:** inventory and equipment, bonuses and metin stones in sockets, upgrading from +0 to +9, sashes, body, hair
  and weapon costumes, potions, drops and metins.
- **Economy and social:** NPC shops, trades between players, groups, guilds, chat and whispers.
- **Quests:** written in C#, with progress saved per character. Only a few exist so far.
- **Operation:** GM commands with a log, account sanctions (suspend, ban, mute), OpenTelemetry metrics, and MySQL,
  PostgreSQL or SQLite as the database.

Also built: storage, private shops, a friends list, guild wars, fishing, mining, the first horse, engagement, divorce and the Wedding Ring (no ceremony yet) and the engine for dungeons.

Not there yet: offline shops, pets, the mount costume, belts, the wedding ceremony and love points, the classic dungeons (no ready-made dungeon ships), and most quest content. The
[backlog](docs/plan/BACKLOG.md) and the [parity list](docs/qa/classic-parity.md) have the full picture.

Most of this is proven with headless bots. Not every system has been tried with the graphical client yet; the backlog
says where.

## What makes it different

- **One simulation thread.** Only the tick changes the world; the network just queues packets
  ([ADR-001](docs/plan/ADR-001-execution-model.md)).
- **Ordered persistence.** Saves go through a background queue, in order. A trade is written as one unit, for both
  players or for neither ([ADR-003](docs/plan/ADR-003-write-behind.md)).
- **Item history.** Each move of an item or of yang is recorded with its origin, destination and reason
  ([item history](docs/design/item-history.md)).
- **The server decides.** Movement, attack range and speed, cooldowns, prices and quantities are checked on the server,
  and packets are limited per connection.
- **Optional negotiated cipher.** ECDH P-256 and AES-GCM for clients that support it; off by default, so the original
  client still connects ([ADR-005](docs/plan/ADR-005-negotiated-cipher.md)).
- **Signed update manifest.** A tool lists and signs the files of a release and the keys of each realm, so they can be checked
  ([guide](docs/docs/Guides/release-manifest.md)).
- **Management API.** For a website and a back office, off by default: server status, characters, sanctions and the GM
  command log; signed commands with receipts; and player accounts, where the login server itself checks every proof
  ([ADR-007](docs/plan/ADR-007-management-api.md)).
- **Player texts in Portuguese and English.** Each account keeps its language (`/language pt|en`). The support is in
  place; most messages still exist in one language only and are being moved.
- **Tests with headless bots.** Bots without a window log in, walk, fight and trade against a real server
  ([headless tests](docs/plan/HEADLESS-TESTS.md)).

Measured results are in [docs/perf](docs/perf/reference-benchmarks.md) and
[docs/qa](docs/qa/performance-2026-12-20.md).

## Run a server

No programming and no .NET install needed: take the download for Windows or Linux (x64) from the
[Releases page](https://github.com/1stc1t1z3n/pallasite/releases), unpack it and follow `START-HERE.md`
(Portuguese: `START-HERE.pt-PT.md`). No game data and no client are included. The same instructions:
[START-HERE](.github/release/START-HERE.md), [START-HERE.pt-PT](.github/release/START-HERE.pt-PT.md).

With Docker, one container holds the whole server: [Docker](docs/docs/Getting%20Started/docker.md).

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
[configuration](docs/docs/Configuration/index.md) lists the files and the
[user guide](docs/docs/Getting%20Started/user.md) has the rest of the setup.

Other commands, also from `src/`:

```bash
dotnet run AppHost/apphost.cs               # Aspire: MySQL, Valkey, auth and game (needs Docker)
dotnet test --solution Pallasite.slnx       # all tests (some need Docker)
dotnet test --project Tests/E2E             # only the scenarios with bots (no Docker)
```

## Structure

| Path | What it has |
|---|---|
| `src/Executables` | `Auth`, `Game`, `Single` (both in one process) and `DocsGenerator` (packet and command pages) |
| `src/Libraries` | `Game.Server`, `Auth.Server`, `Game.Commands`, `Management` (the management API), `Pallasite.Protocol` (packets, cipher, manifest) and its source generator |
| `src/Features` | Optional features, each in its own project and off by default ([how to write one](docs/docs/Guides/features.md)) |
| `src/Core`, `src/CorePluginAPI` | Networking and hosting; the public interfaces of the game |
| `src/Data` | Database access, migrations and caching |
| `src/Tools` | Headless client, load test and the manifest tool |
| `src/Tests` | Unit, database and end-to-end tests |
| `src/Game.Benchmarks` | Benchmarks |
| `src/AppHost`, `src/ServiceDefaults` | Aspire host and shared telemetry setup |
| `docs` | Documentation, and the site built from `docs/docs` |

## Documentation

- **Run a server:** [user guide](docs/docs/Getting%20Started/user.md), [client setup](docs/docs/Getting%20Started/client.md),
  [configuration](docs/docs/Configuration/index.md), [accounts](docs/docs/Guides/account-creation.md),
  [player permissions](docs/docs/Guides/player-permission.md)
- **Develop:** [developer guide](docs/docs/Getting%20Started/developer.md),
  [writing a feature](docs/docs/Guides/features.md),
  [migrations](docs/docs/Guides/dev-migrations.md), [technical rules](CLAUDE.md), [contributing](CONTRIBUTING.md),
  [breaking changes of the plugin API](docs/plugins/API-BREAKS.md) (for plugins written for Quantum Core X)
- **Design:** [trades](docs/design/trades.md), [upgrading](docs/design/item-upgrading.md),
  [bonuses](docs/design/item-bonuses.md), [creating content](docs/design/creating-content.md),
  [quests](docs/design/quests/README.md), [balance](docs/design/game-loop-and-balance.md)
- **Decisions:** the ADRs in [docs/plan](docs/plan)

## Status and roadmap

| Phase | Goal | Status |
|---|---|---|
| 0. Foundations | Build, CI, headless client, first scenarios, load baseline | nearly done |
| 1. Multiplayer core | One simulation thread, write-behind, validation; target of 500 bots on one channel for 1 h | in progress |
| 2. Classic parity | Trades and upgrading (done), private shops, storage, quests, dungeons, wars, mounts | in progress |
| 3. Operation and anti-cheat | Bot detection, GM panel, backups with a tested restore | started |
| 4. Quality of life | Pickup filter, shop search, offline shops, arenas | not started |
| 5. Launch | Closed beta, open beta, launch | not started |

Details and risks are in the [roadmap](docs/plan/ROADMAP.md); tasks are in the [backlog](docs/plan/BACKLOG.md).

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
