# Monsters that call helpers

A monster with a summon number in the monster table calls helpers of that kind while it fights. There is no public source for how; the numbers are
those of the classic game as far as we can tell, and the protections are our choice.

## The call

While it has a target (also while still on its way to it) the monster thinks once a second (our choice of pace), and with 25 % it calls one helper,
if fewer than 3 monsters of that kind are alive in its group. The helper appears within 3 m, on ground one can stand on, joins the group and goes
for the caller's target. A dead helper can be replaced.

## Our protections, always on

- At most `Game:Battle:MonsterHelpersPerFight` helpers in one fight (default 10; 0 calls none).
- Only the first 3 helpers for each life of the caller give experience, yang, items and quest kills; the later ones give nothing, in any fight.
- The helpers leave when the caller dies or gives up; after giving up, the limit of a fight counts from nothing. The 3 that give something do not:
  only a new spawn of the caller starts them again.
- A caller that dies and stands up again, by a reviver or as another monster (resurrection number), loses its helpers and goes on with both
  counts.
- A helper neither stands up again (resurrection number or reviver) nor calls helpers of its own. A reviver among the helpers may bring back one that
  is no helper; what it brings back gives nothing, as always.
- A caller that is stunned or in the middle of a skill calls nobody, nor does one on a map that is closing.
- In a dungeon a helper is a call as any other: no drops, the experience of a call, no kill in the count, and the limit of monsters of the copy holds.
- The draws come from the map's random numbers.
