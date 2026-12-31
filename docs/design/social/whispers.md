# Whispers between channels

A whisper reaches a player on any channel, and on any process of a channel. On the same process nothing changes: no cache, no wait. Built in
`WhisperRelay` (the road between processes) and `WhisperHandler` (what comes before it); scenarios in `E2E/Channels/WhisperChannelsTests.cs`.

## Where a name is looked for

1. In the players of the sender's own process.
2. In the shared cache: the key `friends:online:<name>`, which the friends list keeps for whoever plays (renewed, deleted when he leaves, written
   again if the cache lost it). No key: the sender is told at once that he is not in the game.
3. A staff member who watches has no key. A sender who is staff may know of him, so his whispers ask the processes also without a key.

## What goes over the wire

Two topics of the shared cache, beside those of the shout and the guild lines: `chat:whisper` and `chat:whisper-answer`.

| Step | From, to | With it |
|---|---|---|
| question | the sender's process, all | both names, the sender's kingdom, whether he is in a permission group. No text |
| answer | the process that has the name, the one that asked | he takes it, he refuses, he is not in the game, or the whisper is held back; his name as written; how well he reads the sender's kingdom |
| line | the sender's process, **the one that answered** | the same, and the text |
| answer | that process, the one that asked | delivered, refused meanwhile, or not in the game any more |
| unseen line | the sender's process, all; after a "not in the game" | the text, for a staff member who watches. Nobody answers it |

## Who judges what

| On the sender's process | On the receiver's process |
|---|---|
| the counter of whispers, the chat block, the mute of the account | the box that refuses whispers |
| the links of items, paid after "he takes it" and before the line | whether he watches, and who may know of him |
| the text in the letters the receiver's kingdom reads | the sender's rank and rights: read from the database, by his name |
| | the length of the text, its control characters, a limit a second (`Game:Chat:RemoteLinesPerSecond`, counted apart from the chat lines; the question and the line of one whisper count once) |

## What the sender reads

| Case | Answer |
|---|---|
| delivered | nothing, as on one process |
| no such name, or nobody answers in 2 seconds | "not in the game" |
| he watches and the sender may not know | "not in the game", the same bytes; he reads the whisper, no item is paid |
| the box is on and the sender is not staff | the error "does not accept private messages" |
| a link without the item that pays it | the error that names the item |
| the cache is away | the error "was not delivered, try again", whatever the name, when it is not on this process |
| his process holds it back for its limit | the same error, at once |
| 8 of his whispers are on their way already | the same error, at once |

**Decision (2026-12-28):** when the cache does not answer, or a process holds back whispers for its limit, the sender reads that the whisper was not
delivered and may try again; "not in the game" would be false. Our choice.

These wait the 2 seconds, all others are answered at once:

- the sender is staff, there is another process, and none has the name (or the one that has it may not tell him);
- the key is there and nobody answers: the process of that player died or does not answer, or he is between two channels.

One whisper has one answer: the first that comes is taken, the others are dropped. The text goes to one process, so a player who changes channel
in between reads it once or not at all, and then the sender reads "not in the game"; the item paid for a link stays spent. The whispers of one
sender go one after the other, in order, at most 8 waiting. None of it holds his other packets: he walks and fights while the answer is on its way.

The type of a staff member's whisper (5) is given by the receiver's process, from the groups it reads.
