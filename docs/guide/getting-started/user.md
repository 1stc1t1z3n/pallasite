# User Guide

> :warning: This setup is currently only designed for testing!

In this guide a _User_ refers to someone who wants to run a server with Pallasite.

With Docker instead, one container holds the whole server: [Docker](docker.md).

## Prerequisites

* A Metin2 client compatible with version 40250, with its files unpacked. You have to provide it: this project does not
  distribute or link to one
* The `Pallasite.Single` program. Take the download for Windows or Linux (x64) from the
  [Releases page](https://github.com/1stc1t1z3n/pallasite/releases): it needs no .NET install, and its `START-HERE.md`
  ([read it here](https://github.com/1stc1t1z3n/pallasite/blob/main/.github/release/START-HERE.md)) takes you through
  data, start, first account, backup and update. To build it yourself instead, with the
  [.NET SDK 11](https://dotnet.microsoft.com/en-us/download), from `src` (use `linux-x64` on Linux):

    ```sh
    dotnet publish Executables/Single -c Release -r win-x64 --self-contained
    ```

  The result is in `Executables/Single/bin/Release/net11.0/win-x64/publish`

## Quickstart

`dump_proto.exe` is not part of the client: it is a tool made by others, which you bring yourself.

1. execute the `Eternexus\--dump_proto--\dump_proto.exe` in the (TMP4) client's directory. This should create two files
   directly next to the `dump_proto.exe`:

    * `item_proto`
    * `mob_proto`

   Put these files into the `data` folder next to `Pallasite.Single.exe`

2. Add an `atlasinfo.txt` with the maps of your server ([format](../configuration/atlasinfo.md)). Without it the default
   positions may not match your maps, and a new character does not enter the world

3. Your folder should look like this now:
  
    ```txt
    appsettings.json
    Pallasite.Single.exe
    data/
      atlasinfo.txt
      item_proto
      mob_proto
    [...some other files]
    ```

### Setup client

Replace the contents of the `serverinfo.py` from your client with this:

```py
SERVER_NAME			= "Pallasite"
SERVER_IP			= "localhost"
CH1_NAME			= "CH1"
PORT_1				= 13001
PORT_AUTH			= 11002
PORT_MARK			= 13000

STATE_NONE = "..."

STATE_DICT = {
	0 : "....",
	1 : "NORM",
	2 : "BUSY",
	3 : "FULL"
}

SERVER01_CHANNEL_DICT = {
	1:{"key":11,"name":CH1_NAME,"ip":SERVER_IP,"tcp_port":PORT_1,"udp_port":PORT_1,"state":STATE_NONE,},
}

REGION_NAME_DICT = {
	0 : "",		
}

REGION_AUTH_SERVER_DICT = {
	0 : {
		1 : { "ip":SERVER_IP, "port":PORT_AUTH, },

	}		
}

REGION_DICT = {
	0 : {
		1 : { "name" :SERVER_NAME, "channel" : SERVER01_CHANNEL_DICT, },						
	},
}

MARKADDR_DICT = {
	10 : { "ip" : SERVER_IP, "tcp_port" : PORT_MARK, "mark" : "10.tga", "symbol_path" : "10", },
}
```

For more information see [Client](client.md)

### Your own settings

Put your settings in `appsettings.local.json`, next to `appsettings.json` (it is not in the download, so an update that
replaces the shipped files leaves it). `Pallasite.Single`, `Pallasite.Game` and `Pallasite.Auth` read it after
`appsettings.json` and `appsettings.{Environment}.json`; environment variables and the command line still win. A fault in
it stops the start, with the line. Keep it when you move to a new version.

A list that is in two of your files is joined entry by entry: the first entry of the later file changes the first one of
the earlier, and what the earlier one has beyond that stays.

```json
{ "Hosting": { "IpAddress": "0.0.0.0", "AdvertisedIpAddress": "192.168.1.10" } }
```

### Startup

```sh
./Pallasite.Single.exe
```

Once you see

```
Start listening for connections on 127.0.0.1:11002 (auth)
Start listening for connections on 127.0.0.1:13001 (game)
```

you can connect to the game & auth server from the same machine. To accept players from other machines, set
[`Hosting:IpAddress`](../configuration/common.md#hosting) (for example `0.0.0.0`) and `Hosting:AdvertisedIpAddress` to the address
they reach it at. The migrations create a default account in every environment:

```txt
username: admin
password: admin
```

It only works in `Development`. Its password is public, so outside `Development` `Pallasite.Single` and
`Pallasite.Auth` (also the Docker image) replace it at the first start by the hash of a random secret nobody knows:
`admin`/`admin` is refused with a wrong password. This happens only while the password is still the seeded one, so the
account, its character `Admin` and its items are kept, and a password you set yourself stays.

Its character `Admin` (PID 1) is seeded in the `Operator` group, i.e. a GM with a known password. Outside the
`Development` environment, `Pallasite.Single` and `Pallasite.Game` (also the Docker image) remove that grant at
start while the account's password is the seeded one or the locked one, so the published executables run in
`Production` without it: `admin` is then a normal player. Once the account has a password of yours, the grant is left
alone, including one you add again. `Pallasite.Game` must be able to read the account table in the same database:
if it does not find the accounts there, it removes the grant, and if it has no right to read them, the start stops.
`Development` (`DOTNET_ENVIRONMENT=Development`, or `--environment=Development` on the command line) keeps it;
`dotnet run`, Aspire and the E2E tests use it.

### First account outside Development

There is no registration in the server. Make an account with the program itself, from its folder (the download has
`create-account.cmd` / `create-account.sh` for this):

```sh
./Pallasite.Single create-account
```

It asks for a name (2 to 30 letters and digits) and a password (4 to 16 characters), shows the delete code of the
account and exits. The account is a normal player. To make one of its characters a GM:

1. Log in, create a character and note its PID (`players.Id`).
2. Add a row with its PID (not 1) and the `Operator` group id (`45bff707-1836-42b7-956d-00b9b69e0ee0`) to
   `PermissionUsers` and restart (or run `/reload_perms` as a GM).

If you copy a development database to production, the `admin` account is locked at the first start there (and
PID 1 loses `Operator`): `admin`/`admin` stops working. To use it again, set your own bcrypt hash as its `Password`
(`UPDATE accounts SET Password = '<hash>' WHERE Username = 'admin'`); it is then kept on the next starts. To make
`Admin` a GM again, add its `PermissionUsers` row back (step 2 above, with PID 1).

Note: the character `Admin` (PID 1, level 99, gold and items) stays in the database, without GM and without a
usable password until you set one; delete it with its items if you do not want it.

## Next steps

By default, the server will start fine but many configurations may be missing. Please add them to add additional
features / data: [Configurations](../configuration/index.md)
