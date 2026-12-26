# Pallasite server: start here

This is a Metin2 server. You do not need to install .NET or a database. It is an early pre-release, for trying out.

**No game data is included** (no items, no monsters, no maps, no client). You need your own client, version 40250
(TMP4), and its data. Without them the server starts, but there is nothing to play.

Portuguese: [START-HERE.pt-PT.md](START-HERE.pt-PT.md).

## 1. Check and unpack

To check the download, compare its SHA-256 with its line in `SHA256SUMS.txt` (Windows PowerShell:
`Get-FileHash <file>`; Linux: `sha256sum <file>`).

- **Windows:** right-click the zip, *Extract All*, into a folder inside your own user folder, such as
  `C:\Users\<your name>\Pallasite`. Do not run it from inside the zip, and do not use `Program Files` or the root of
  `C:\`, where other users of the computer may read your files.
- **Linux:** in your home folder, `tar -xzf pallasite-server-<version>-linux-x64.tar.gz`, then open a terminal in the
  new folder.

## 2. Add the game data

Put these three files in the `data` folder:

| File | Where it comes from |
|---|---|
| `item_proto` | `dump_proto.exe`, somebody else's tool (see below); it writes the file next to itself |
| `mob_proto` | the same program |
| `atlasinfo.txt` | a text file with one line for each map: name, x, y, width, height |

`dump_proto.exe` is **not part of the client**: it is a tool made by others, which you have to find yourself. It is
often shipped with client editing kits, as `Eternexus\--dump_proto--\dump_proto.exe`.

`atlasinfo.txt` for the three starting maps of the original game (check that they match your maps):

```
metin2_map_a1	409600	896000	4	5
metin2_map_b1	0	102400	4	5
metin2_map_c1	921600	204800	4	5
```

The other files are optional and add monsters on the maps, shops, experience and so on. `data\README.txt` lists them;
they are described in <https://github.com/1stc1t1z3n/pallasite/tree/main/docs/docs/Configuration>.

## 3. Make the first account

Do this before you start the server. To add accounts later, **stop the server first**.

In the same folder, double-click `create-account.cmd` (Linux: `./create-account.sh`). Type a name and a password
(4 to 16 characters; nothing shows while you type the password). Write down the delete code that it shows.

The account `admin` / `admin` does not work here: its password is public, so the server disables it.

The new account is a normal player. To make a character a game master, see
<https://github.com/1stc1t1z3n/pallasite/blob/main/docs/docs/Getting%20Started/user.md>.

## 4. Start

- **Windows:** double-click `start-server.cmd`. If Windows says it protected your PC, that is because the program is not
  signed: continue (*More info*, *Run anyway*) only if you downloaded it from the Releases page of the project.
- **Linux:** `./start-server.sh`

It is ready when you see these two lines:

```
Start listening for connections on 127.0.0.1:11002 (auth)
Start listening for connections on 127.0.0.1:13001 (game)
```

Warnings before them are normal at first: the database is being made, and the server says which optional files it did
not find. A warning about `item_proto`, `mob_proto` or `atlasinfo.txt` means that `data` is not complete. `127.0.0.1`
means that **only this computer can connect**.

## 5. Connect the client

In your client, `serverinfo.py` must point to IP `127.0.0.1`, auth port `11002` and channel port `13001`. The whole
file and how to pack it again:
<https://github.com/1stc1t1z3n/pallasite/blob/main/docs/docs/Getting%20Started/client.md>.

## Stopping

Press **Ctrl+C** in the server window and wait until you see the line `Write-behind stopped` with `0 not written`. Do
not just close the window: the last changes may not be saved. If Windows then asks *Terminate batch job?*, the server
has already stopped.

## Back up

Everything about accounts and characters is in `data/database.db`. Stop the server, then copy every file whose name
starts with `database.db` to a safe place. To restore, stop the server and put them back.

## Update without losing data

1. Stop the server and back up (above).
2. Unpack the new version into a **new** folder.
3. Copy from the old `data` folder into the new one everything **except** `quests/shipped`.
4. If you made `appsettings.Production.json`, copy it too.
5. Start the new one. It updates the database by itself. An older version may not read an updated database, so keep the
   backup.

Put your own settings in `appsettings.Production.json`, not in `appsettings.json`, which each version replaces.

## Playing from other computers

By default the server accepts this computer only. For your **local network**, create a file named
`appsettings.Production.json` next to the program, with the address of this computer in that network (Windows:
`ipconfig`, the *IPv4 Address*), and restart:

```json
{ "Hosting": { "IpAddress": "192.168.1.20" } }
```

The other computers use that address in `serverinfo.py`. **Passwords are not encrypted on the local network either**, so
do this only on a network you trust. If the system asks whether to let the program receive
connections, allow it for private networks only.

**Opening it to the internet is a different thing and is not covered here.** This is an early pre-release; anyone in the
world could try to connect, and the original client does not encrypt what it sends, passwords included. Do not
forward ports on your router for it unless you know how to look after a public server.

## Usual problems

| What you see | What to do |
|---|---|
| *address already in use* / *only one usage of each socket address* | a server is already running, or another program uses port 11002 or 13001. Close it. These two ports are fixed in this package |
| warnings about `item_proto`, `mob_proto`, `atlasinfo.txt` | the files are not in `data`, or have other names (Windows may hide a `.txt` ending) |
| the client logs in but does not enter the world | `atlasinfo.txt` does not have the map, or does not match your maps |
| wrong password with `admin` / `admin` | expected: make your own account (step 3) |
| *The database is busy* from `create-account` | stop the server first, then run it again |
| every login is refused after many wrong tries | wait 5 minutes |
| the client cannot connect from another computer | see *Playing from other computers* |
| Linux: *Couldn't find a valid ICU package* | install the ICU library of your distribution (`libicu`) |
| Linux: *Permission denied* | `chmod +x Pallasite.Single *.sh` |

The server also writes its log to the `logs` folder.

## Licence and source

Pallasite is under the Mozilla Public License 2.0 (file `LICENSE`); what else the download carries is in
`THIRD-PARTY-NOTICES.txt`. The source of this program is at
<https://github.com/1stc1t1z3n/pallasite>, at the tag of the version you downloaded. It is an independent project, not
affiliated with Webzen or Gameforge.
