# The wait before leaving

`/logout`, `/quit` and `/phase_select` (log out, close the game, change of character) do not happen at once.

## Rules

| Rule | From |
|---|---|
| 3 seconds, or 10 in a fight; chosen when the player asks. A line each second says how many are left | the classic behaviour; no public source |
| asking again, with any of the three, cancels. Moving does not | the classic behaviour; no public source |
| a plain close-range hit, given or taken, cancels for both and says so. Arrows, spells and skills do not | the classic behaviour; no public source |
| with a trade, a shop, a storage or an upgrade open, or one of them being written, the wait does not start and says why | the classic behaviour; no public source |
| a lost connection or a closed program leaves at once | the classic behaviour; no public source |
| "in a fight" is a hit, an arrow or a skill given to or taken from a player or a monster in the last 10 seconds, by one clock | ours |

Options: `Game:Logout:Seconds` and `Game:Logout:FightSeconds` (0 is no wait; the second is also how long a fight counts).

## What else happens during the count

| Case | What happens |
|---|---|
| a kick, a server stop, a staff command | no wait |
| death | the count goes on (the killing blow cancels it if it is a plain close-range hit); the dead who leave keep their own rule, the wait of that death |
| a warp that loads the character anew | the count is gone with it |
| a move within the map, a wedding hall, a duel, a match, a war, a dungeon | the count goes on, and at its end leaving does what it always did there |
| a second login of the account | the old session ends at once, and the count with it |

A character that stays standing in the world after a lost connection is a later idea: nothing of it is built.
