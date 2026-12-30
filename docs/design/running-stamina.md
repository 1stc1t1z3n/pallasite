# The stamina of running

Source for the rule: the French official wiki, [Max. Endurance](https://fr-wiki.metin2.gameforge.com/index.php/Max._Endurance). Where it says nothing, the line
says "no public source" and the number is a setting (`Game:Stamina`).

## Rule

| Point | Rule | Source |
|---|---|---|
| Maximum | 800 + 5 for each point of vitality, the same for every class; worn bonuses of maximum stamina add to it | public wiki |
| Falls | 25 a second (`FallPerSecond`), only while running on foot within 20 seconds (`AfterAttackSeconds`) of an own attack | public wiki for the fall in a fight; the numbers no public source |
| Does not fall | standing, walking, on a mount, or running without having attacked | public wiki for the mount; else no public source |
| On a mount | it neither falls nor comes back | public wiki |
| At 0 | the character only walks; it can still hit | public wiki |
| Comes back | in one go to the maximum, after 3 seconds standing (`StandSeconds`) or 5 walking (`WalkSeconds`); the wiki says 4 | no public source |
| Level gained, Fruit Cake (50022, `FruitCakeItem`) | fills it | no public source; the cake is kept when there is nothing to fill |
| Orc Stubbornness (70040) | worn in a special place, 50 % less fall (the effect `StaminaSaver` of `Game:Special:Kinds`); it wears out by wearing time | no public source |
| Forms without a walking motion | at 0 the character stands where it is and cannot hit until it comes back | public wiki |
| Saved | with the character; a saved 0 is a full bar at the next login | no public source |

`Game:Stamina:Enabled: false` turns it off: nothing falls, nobody is made to walk and the client is told a maximum of 0.

## What the client shows and sends

The server sends:

- the value (point 9) and the maximum (point 10) as ordinary character points;
- when a fall begins, the point, then the chat command `StartStaminaConsume <loss a second> <value>`; nothing at each step, the client counts by itself;
- when it ends (he stands, walks, mounts, dies, or 20 seconds passed since the last attack), the point, then `StopStaminaConsume <value>`;
- at 0, in this order: the point, the walk mode (GC 111, `TPacketGCWalkMode`: vid and mode, run 0, walk 1) to himself and those around, then `StopStaminaConsume 0`;
- a new start with the new numbers when the value or the loss changes during a fall (level, cake, the Orc Stubbornness put on or taken off);
- the walk mode again when it may run, and to whoever comes into view of a walker.

The client sends `/set_walk_mode` and `/set_run_mode` (its own key); the server tells those around.

## The server decides the pace

A walking character, spent or by its own choice, is held to a walker's pace by the movement check. When the walk begins there is the usual room for delay (the step
under way, which may still end at a run, and the budget of the check); a client that goes on running is put back like any other excess of speed.

The fall goes by the ground covered, counted as the time it takes to run it, so reports that arrive late or far apart cost the same as frequent ones. It counts
for every movement packet, those of attacks and skills too, and a character that covers ground is not standing. On foot, more ground than a walker covers is
charged as running (with a second of walking as room for a late report), whatever the walk mode says. A form without a walking motion runs even with the walk chosen, and is charged as a runner.

The client counts a fall by itself, so in a long one its number may drift from the server's; it is set right at each start and stop. The point sent again
every few seconds would be a cheap correction; it is not built.

## Cost

500 players running and losing stamina at once: under 0.1 ms more a tick on a developer machine, no allocation.
