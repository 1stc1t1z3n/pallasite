# Developer Guide

* _Server_ refers to Pallasite
* _Client_ refers to a Metin2 client compatible with version 40250

## Prerequisites

* The [.NET SDK 11](https://dotnet.microsoft.com/en-us/download) (`src/global.json` has the version)
* A Docker compatible container runtime, for Aspire and for the tests that use a real database or cache
* A client of your own. The repository does not have one and does not link to any

## Setting up the project

### 1. Clone the repo and build

```sh
git clone https://github.com/1stc1t1z3n/pallasite.git
cd pallasite/src
dotnet build Pallasite.slnx -warnaserror
```

### 2. Add the game data

The data comes from your client and your server files; it is never committed. Put it in the `data` folder of the project
you start: `src/Executables/Single/data` or `src/Executables/Game/data`. The files are listed in
[Configuration](../configuration/index.md#additional-config-files).

### 3. Start the server

All commands run from `src`. The simplest way needs no Docker: auth and game in one process, SQLite and an in-memory
cache.

```sh
dotnet run --project Executables/Single
```

To run auth and game apart, with MySQL and Valkey in containers, start the Aspire host. Its dashboard asks for the two
passwords, `db-pw` and `cache-pw`, the first time.

```sh
dotnet run Executables/AppHost/apphost.cs
```

### 4. Set up the client

See [Client](client.md).

### 5. Connect

1. Start the client
2. Log in with username `admin` and password `admin` (this account only works in `Development`, which is what
   `dotnet run` uses)
3. Join the server

## Tests

```sh
dotnet test --solution Pallasite.slnx       # everything; some tests need Docker
dotnet test --project Tests/E2E             # the scenarios with headless bots, no Docker
```

## Further Reading

* [Account Creation](../guides/account-creation.md)
* [Migrations](../guides/dev-migrations.md)
* [Contributing](https://github.com/1stc1t1z3n/pallasite/blob/main/CONTRIBUTING.md)
