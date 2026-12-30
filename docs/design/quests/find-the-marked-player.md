# Goal proposal: find the marked player

Status: proposal, not built. The classic game has a level 1 quest in which a new player looks for another player that the game marks for him
([Look for the experienced soldier](https://en-wiki.metin2.gameforge.com/index.php/Look_for_the_experienced_soldier)). No public
source for its exact rules was checked, so everything below is our choice.

## The rule

- A step asks for it with `goal found: find marked player "..." | "..."`.
- When the step begins, the server picks one player of the same kingdom, on the same map and channel, who is not the seeker, not dead, not in a copy of a
  map and not hidden. It never picks by anything the client sends.
- The mark is the arrow of the quest, on that player. It moves with him. Nobody else sees it, and the one who is marked is not told.
- The goal counts when the seeker clicks the marked player from the range of a talk. The server checks the range.
- If the marked one leaves the map, dies or logs out, another is picked. With nobody to pick, the step says so and picks when somebody comes.
- The mark is not saved: after a new login another is picked.

## Limits

- One mark for each seeker. It gives no way to follow a chosen player: the pick is random and the seeker cannot ask for another one until the marked one
  is gone.
- Only on maps where players cannot attack their own kingdom, so the arrow does not help to kill anybody.
- A quest with this goal is done once: two accounts beside each other would otherwise repeat it for the prize.

## Open questions

- On an empty realm, may the step be passed after some minutes, so that a new player is never stuck? Recommendation: yes, after 5 minutes.
- Does the original client draw an arrow on a moving player as it does on an NPC? To be tried with the client before building.
