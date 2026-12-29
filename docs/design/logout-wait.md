# The wait before leaving

`/logout`, `/quit` and `/phase_select` (log out, close the game, change of character) do not happen at once.

## Rules

| Rule | From |
|---|---|
| 3 seconds, or 10 in a fight; chosen when the player asks. A line each second says how many are left | the classic behaviour; no public source |
| asking again, with any of the three, cancels. Moving does not | the classic behaviour; no public source |
| a plain close-range hit, given or taken, cancels for both and says so. Arrows, spells and skills do not | the classic behaviour; no public source |
| with a trade, a shop, a storage, a craft window (alchemy, brewing, ore smelting, sash) or an upgrade open, or one of them being written, the wait does not start and says why; one that is open or being written when the count ends cancels it, with the same line | the classic behaviour; no public source |
| for 10 seconds after a trade, shop, storage, craft or upgrade window has closed, the wait does not start either, and a line says how long is left | the classic behaviour; no public source |
| asking to leave ends a craft window or a storage question that only waits for an answer, and those seconds run from there. A trade starts them only for who asked for it, put something in or accepted; one he took no part in is cancelled by the asking and the count starts. One asked of somebody who is counting is refused (our choice) | no public source |
| a lost connection or a closed program leaves at once | the classic behaviour; no public source |
| a poison or a fire comes back with the time it had left and bites no more. The poison still stops the natural recovery of life and SP, and an antidote ends it; the fire is only seen. Either can be set anew at once. A saved one of these, a stun or a slow with no time is dropped, and one longer than it can be is cut (our choice) | no public source |
| a finished `/logout` ends with the phase packet, number 0 ("close"), and then the connection closes, so a client can tell it from a lost connection; a kick does not send it. `/quit` sends the word "quit" before it closes | ours |
| "in a fight" is a hit, an arrow or a skill given to or taken from a player or a monster in the last 10 seconds. A bite of poison or fire does not count (the ways out of a map do count it) | ours |

Options: `Game:Logout:Seconds` and `Game:Logout:FightSeconds` (0 is no wait; the second is also how long a fight counts), and `Game:Logout:AfterWindowSeconds` (10; 0 is none).

## What else happens during the count

| Case | What happens |
|---|---|
| a kick, a server stop, a staff command | no wait |
| death | the count goes on (the killing blow cancels it if it is a plain close-range hit); the dead who leave keep their own rule, the wait of that death |
| a warp that loads the character anew | the count is gone with it; one that ends while the warp is under way is dropped without a line |
| a move within the map, a wedding hall, a duel, a match, a war, a dungeon | the count goes on, and at its end leaving does what it always did there |
| a skill's wait | kept over a login when more than `Game:Skills:CooldownSaveSeconds` are left (our choice) |
| a second login of the account | the old session ends at once, and the count with it |
| the return after any leaving | life, SP and the time left of the effects are what they were: an effect's time stands still while away; in a dungeon the deaths and kills counted stay counted (no public source) |

A character that stays standing in the world after a lost connection is a later idea: nothing of it is built.
