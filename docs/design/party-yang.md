# Yang picked up in a party

Status: implemented in `PlayerEntity.YangShare.cs`. There is no public source for this rule; it is the classic game's as we know it.

## The rule

Yang that a member of a party picks up from the ground is split in **equal parts** among

- the one who picks up, and
- every other member who would share a kill's experience with him ([party-experience.md](party-experience.md)): in the game, **alive**, on the same map, **taking part**
  ([party-taking-part.md](party-taking-part.md)), and within **50 m of the one who picks up**.

What is left of the division goes to the one who picks up, and so does a pile too small to divide. 1,000 yang for three is 334, 333 and 333.

It is the same for every pile, whoever made it: a monster, a stone, or a player who dropped yang. Who may pick a pile up does not change.

## Full purses and busy ones

| Case | What happens |
|---|---|
| A member's part would take him to the limit (`YangLimit`) | his part goes to the one who picks up |
| A member's yang is being written by another action (the market, the guild's money), or he is in a match or watches | the same |
| The part of the one who picks up, with what came to him, would take him to the limit | he is refused, as when alone: the pile stays whole and nobody gains |
| The yang of the one who picks up is being written by another action | he waits for it, and then everything is asked again |

## One write

The new purse of every member goes to the database in one unit: all of them or none. When it is refused, the parts leave memory, the pile can be picked up again, and nobody
is told that he gained. As with every unit of several characters (a trade), a refusal ends the session of each of them. The movement log has a line of each member with his own part
(`YangPickedUp`, written as totals). The sum of the parts is always the pile.

Each member reads his own part: one `CharacterPointChange` of yang with the amount and his new total.

## The third hand

The yang of a kill that goes straight to the purse (`ThirdHand`, [special-slots.md](special-slots.md)) counts as picked up by the one who wears it: the same parts, in the same
one write. If it cannot be taken, the piles fall to the ground and are split when they are picked up.

## Tests

`ItemDropPersistenceTests.PartyYang` (the parts, who is not counted, full purses, a refused write, a yang unit in flight, the third hand) and `E2E/PartyYangTests` (three
members, one far away).
