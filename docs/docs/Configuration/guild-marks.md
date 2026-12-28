# Guild marks

The guild mark is the small picture the client draws by the names of a guild's members. The client fetches the marks on a second connection to the
game port, apart from the one it plays on. Nothing has to be configured.

## The connection

- The character list carries a pair (handle and key). It is random, made by this server, and lasts as long as the player's login.
- The client opens the connection with that pair instead of answering the handshake. A wrong pair closes it.
- The connection is nobody's: it is not counted as a player and takes no place in the server. It takes only the mark packets and ping answers;
  anything else closes it. It ends when the player's login ends.
- A wrong key for a pair the server knows counts for its address with the failed logins. A pair it does not know is only refused: a client
  keeps the one it had before a restart.
- Where the login cipher is required, the client sends its hello after the mark login.
- An account may hold 2 such connections and make 60 requests a minute on them (our choice). With several game processes, each counts its own.

## What the client asks

- **The list:** which mark each guild has. A guild numbered above 65535 cannot be told to the client and is left out, with one line in the log.
- **A sheet:** the client keeps the marks on up to 5 sheets of 1280, cut in 80 blocks. It sends a checksum of each block it has and gets only the
  blocks that differ.

The server builds the list and the sheets once and keeps them. With several game processes, what one of them changed is seen on another within
30 seconds.

A guild gets the lowest free mark number with its first mark and keeps it. The mark goes with the guild when it is disbanded.

## Uploading

The guild's owner uploads the mark from the client, once the guild is level 3
(the game's German and English wiki pages on guilds). An empty picture takes the mark down. The client gets no answer: an upload that is not allowed does nothing.
An account may upload 5 times a minute in each game process (our choice).

## Emblem

A guild with a plot may show a picture of its own on it (see [guild land](guild-land.md)). The guild's owner uploads it from the client, on the
same connection as the mark, and other players' clients fetch it when they see the plot. An account's uploads of marks and emblems are counted
together (5 a minute), and it may ask for 240 emblems a minute (our choices).

The server keeps a JPEG of 64 by 128 pixels, baseline or progressive, of at most 32 KB (our choice). It checks how the file is put together and
does not decode the picture. Comments and the data a program adds to the file (EXIF, colour profile) are left out of what is kept, and the
client that sent it then fetches the server's copy. An upload that is not allowed does nothing. The picture is deleted with the guild and kept when the plot is lost; while the guild has
no plot, nobody is given it.
