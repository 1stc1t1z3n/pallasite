# Biologist

Status: built, as a script in the quest language: the page [The Biologist](../../guide/guides/biologist.md) holds the whole script with invented numbers and the tests play it. Parity rows in `docs/project/classic-parity.md` (source [Biologist Quests](https://en-wiki.metin2.gameforge.com/index.php/Biologist_Quests)).
No game table is in this repository: the levels come from the realm's `quests/biologist.quest`. No script means no Biologist.

## What a player does
1. Talks to the Biologist (the `npc` of the script) and accepts. From then on one **step** is open at a time.
2. Brings the **piece** of the step (dropped by the monsters of the step) one at a time. Each hand-in is rolled: accepted (counts) or spoiled (lost, does not count). After each hand-in there is a **wait** before the next piece is taken; a piece handed in too early is refused and kept.
3. The **elixir** raises the chance of the next piece (once, consumed by the next roll). It is refused when it could not matter (wait not over, pieces done, already drunk).
4. With the last piece in, the step asks for its **soul stone** (no wait). Handing it in gives the box of the step and the lasting bonus, and opens the next step.
5. A step with a choice of bonuses asks which one when the stone is handed in; the pick is kept.
6. The next step opens in a talk, once the player has its level.

The **quest panel** shows the open step: the piece or stone asked with how many are accepted, and while the wait runs the time left (whole hours, rounded up; minutes in the last one). A panel line is a text, not a clock.
The player always sees what is asked, how many were accepted and when they can come back: the Biologist says it, also after each hand-in. A refused piece says so plainly.

## Rules
- **One hand-in is one write unit**: the piece leaves, the count, the wait and the elixir flag are set together, after the roll. The stone's unit gives the box and the step's move together, once per character. A refused unit puts the saved flags back (`Grant.Undo`) and the piece stays.
- **Two at once**: the second hand-in meets a pending reward and is answered "busy"; one piece is taken.
- **The wait runs on the server's clock**, offline too (seconds since 2026-01-01 in a flag). Death and relog change nothing. A character over the level of a step does the steps in order; none is lost.
- **Lasting bonuses** are not stored: they are worked out from what the quest has paid, at login and at every equipment change, as a third source beside the worn items and the costumes. They show in the character window and are kept in a transformation or a copy. The realm allows each by name, with a highest value (`Game:Quests:Limits:LastingBonuses`). There is **no migration**: what was saved before the script is read by its `was` lines.
- Drops: the piece and the stone of a step are quest drops, only for the player of the quest and only while that step is open. The items must carry the anti-flags GIVE, SELL, SAFEBOX and MYSHOP (the quest manager checks them).
- Life at the login: the lasting bonuses are added before the saved life is restored, so a full life with a MAX_HP bonus stays full (a relog test).

## Our choices (no public source for the numbers)
- 60 % accepted, 90 % with the elixir, suggestions with no public source. The wait is 24 h, one piece a day, after an accepted and after a refused one alike ([Orc Tooth](https://de-wiki.metin2.gameforge.com/index.php/Die_Forschung_des_Biologen_(Orkzahn))). All changeable in the script. Who is already waiting keeps the end that was saved.
- The bonus is given at the Biologist when the stone is handed in (no second NPC).
- The elixir is kept through a refusal that made no roll.
- Texts are our own, PT-PT and EN, numbers in digits, no command named.

## Tests
`E2E/Quest/BiologistTests` (a full step, a spoiled piece, the elixir, two at once, a relog in the wait, the bonus after relog and an equipment change, a choice, the drops, the panel, every state saved before the script), `ItemDropPersistenceTests.Biologist` (refused units), `QuestFilesStartTests` (the old file at the start), `QuestScriptTests` (the words, and the page itself).
