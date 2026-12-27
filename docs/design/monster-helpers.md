# Monsters that call helpers

A monster with a summon number in the monster table calls helpers of that kind while it fights. There is no public source for how; the numbers are
those of the classic game as far as we can tell, and the protections are our choice.

## The call

While it has a target (also while still on its way to it) the monster thinks once a second (our choice of pace), and with 25 % it calls one helper,
if fewer than 3 monsters of that kind are alive in its group. The helper appears within 3 m, on ground one can stand on, joins the group and goes
for the caller's target. A dead helper can be replaced.

## Our protections, always on

- At most `Game:Battle:MonsterHelpersPerFight` helpers in one fight (default 10; 0 calls none).
- Only the first 3 give experience, yang, items and quest kills; the later ones give nothing.
- The helpers leave when the caller dies or gives up; the next fight counts from nothing.
- In a dungeon a helper is a call as any other: no drops, the experience of a call, no kill in the count, and the limit of monsters of the copy holds.
- The draws come from the map's random numbers.
