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

## Each share is a pick-up of its own

The pile is taken once and split; then every share is written alone, a unit of that player's row. Yang on the ground is in memory only, so one write for all would protect
nothing, and would make one member's trouble everybody's.

- **Held while it waits.** From before his purse changes until the database answers, a player's yang is held as in every other move of yang: no snapshot of him is written, no
  trade, drop or market action moves it, and a logout or a warp waits for the answer before its last save. A pick-up alone is the same code with one share.
- **Written.** He reads his own part: one `CharacterPointChange` of yang with the amount and his new total.
- **Refused.** It leaves his purse alone and lies on the ground as a pile of that amount, where the pile lay, for whom the pile was. When every share is refused the pile itself
  stays. His session ends, as after any refused write; nobody else's is touched.
- **Not known** (the connection to the database was lost during the commit). His session ends and nothing of it is written again; the next login reads what the database has. The
  share is not put down, since the database may have it.

Each share is settled and put down on its own: an error with one is logged and changes nothing for the others, and the pile leaves the map in any case. A pile whose time ran out
while the answer was awaited has left already; its refused shares are put down all the same.

So what is written, not known and on the ground is always the pile, with one exception: a map copy (a dungeon) that closed while the answer was awaited takes nothing more on its
ground, so a share refused after that is lost with it, as everything that lay there. The movement log has a line of each member with his own part (`YangPickedUp`, written as totals).

## The third hand

The yang of a kill that goes straight to the purse (`ThirdHand`, [special-slots.md](../items/special-slots.md)) counts as picked up by the one who wears it: the same parts, held and
written in the same way. A refused part falls to the ground where the monster died. When the wearer's own part does not fit, the piles fall as usual and are split when they are
picked up.

## Tests

`ItemDropPersistenceTests.PartyYang` (the parts, who is not counted, full purses, a share refused while the member tries other things, a session replaced by another selection, a
logout and a warp in flight, an answer that is not known, a put-down and a message that fail, two piles in one tick, a pile that ran out and a copy that closed meanwhile, the
third hand; the sum in each) and `E2E/Party/PartyYangTests` (three members, one far away).
