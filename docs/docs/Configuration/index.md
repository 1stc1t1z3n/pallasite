---
tags: [user]
---
import Tabs from '@theme/Tabs';
import TabItem from '@theme/TabItem';

# Configuration

> [!NOTE]
> While we try to support as much of the previous functionality not everything can be replicated due to different
> constraints. If you think something should be supported please make a PR.
>
> Pallasite tries to implement Metin2 in a modern way. Some things may not match the new workflow. However we want to
> collect some scripts here to help migrating or importing legacy data into Pallasite.

Pallasite uses [Microsoft.Extensions.Configuration](https://learn.microsoft.com/en-us/dotnet/core/extensions/configuration) which can have multiple data sources (i.e. json files, command line args, environment variables). Feel free to read into their docs do get a better understanding about overriding and naming.

The following configuration providers are supported by default

* _hardcoded configs in the app (see default value)_
* `appsettings.json`: `{"Section":{"SomeKey": "SOME_VALUE"}}`, `{"Section:SomeKey": "SomeValue"}`
* Environment: `SECTION__SOME_KEY=SOME_VALUE`
* Command Line: `--SECTION:SOME_KEY SOME_VALUE`, `--SECTION:SOME_KEY=SOME_VALUE`. An option without a section that the server does not know, such as a misspelt `--check-quests`, is refused: nothing starts, and the options there are get listed (`--help` lists them too)

The order is important. The providers are applied on after another. The last is the most important overriding all previous providers. It is not possible to remove configuration from previous providers as of now.

Passwords and other secrets belong in environment variables, not on the command line, where other programs on the machine can read them.

The following examples are equivalent

<Tabs>
  <TabItem value="cli" label="Command Line" default>
    ```sh
    --database:provider sqlite
    ```
  </TabItem>
  <TabItem value="enve" label="Environment">
    ```env
    DATABASE__PROVIDER=sqlite
    ```
  </TabItem>
  <TabItem value="json" label="appsettings.json">
    ```json
    {
      "Database": {
        "Provider": "sqlite"
      }
    }
    ```
  </TabItem>
</Tabs>


## Settings

> [!WARNING]
> 🏗️ This area is work in progress and might not be up to date

Depending on your application you have different settings:

* [Auth](auth.md)
* [Common](common.md) (equal in all apps)
* [Game](game.md)

> [!TIP]
> By default, Pallasite comes with a preexisting `appsettings.json` file next to the executable. You can create a
`appsettings.Production.json` to override values without touching the base config file

## Additional config files

The following files will be loaded from the `data` directory in the directory where the `Game` executable is. The
default path in development is `src/Executables/Game/data`

* `936skilltable.txt`
* [atlasinfo.txt](atlasinfo.md)
* [exp.csv](exp.md)
* [exp_guild.csv](exp_guild.md)
* [shops.tsv](shops.md)
* [fishing.json](fishing.md)
* [mining.json](mining.md)
* [jewellery_ores.txt](jewellery-ores.md)
* [alchemist.json](alchemist.md)
* [brewing.json](brewing.md)
* `group.txt`
* `group_group.txt`
* [`item_proto`](item_mob_proto.md)
* [`mob_proto`](item_mob_proto.md)
* `skilltable.txt`
* [`maps/*/boss.txt`, `maps/*/npc.txt`, `maps/*/regen.txt`, `maps/*/stone.txt`](spawns.md)
* `maps/*/Town.txt`: one line (`x y`, used for every kingdom) or four, in this order: common, Shinsoo, Chunjo, Jinno. The numbers are in map cells of 100 world units, from the corner of the map. A point on blocked ground or outside the map is named at the start with its map and takes the nearest one that serves.
