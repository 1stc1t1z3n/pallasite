# Biologist

Status: built. Code in `src/Libraries/Game.Server/Biologist/` (the file, the rules, the service), `Quest/BiologistQuest.cs` (the quest), `Texts/Biologist.cs`. Parity rows in `docs/qa/classic-parity.md` (source [Biologist Quests](https://en-wiki.metin2.gameforge.com/index.php/Biologist_Quests)).
No game table is in this repository: the steps come from the operator's `biologist.json` (see `docs/docs/Configuration/biologist.md`). No file means no Biologist.

## What a player does
1. Talks to the Biologist (the NPC of the file) and accepts. From then on one **step** is open at a time.
2. Brings the **piece** of the step (dropped by the monsters of the step) one at a time. Each hand-in is rolled: accepted (counts) or spoiled (lost, does not count). After each hand-in there is a **wait** before the next piece is taken; a piece handed in too early is refused and kept.
3. The **elixir** raises the chance of the next piece (once, consumed by the next roll). It is refused when it could not matter (wait not over, pieces done, already drunk).
4. With the last piece in, the step asks for its **soul stone** (no wait). Handing it in gives the box of the step and the lasting bonus, and opens the next step.
5. A step with a choice of bonuses asks which one when the stone is handed in; the pick is kept.

The **quest panel** shows the open step (`content/quests/biologist.json`, PT-PT and EN): the piece or stone asked with how many are accepted, and while the wait runs the hours left (rounded up, updated at each hour; under 1 h says so). A panel line is a text, not a clock.
The player always sees what is asked, how many were accepted and when they can come back: the talk, and a line after each hand-in, say it. A refused piece says so plainly.

## Rules
- **One hand-in is one write unit** (`GrantAsync`): the piece leaves, the roll is made, the count, the wait and the elixir flag are set together. The stone's unit gives the box and the step's move together, once per character. A refused unit puts the saved flags back (`Grant.Undo`) and the piece stays.
- **Two at once**: the second hand-in meets a pending reward and is answered "busy"; one piece is taken.
- **The wait runs on the server's clock**, offline too (seconds since 2026-01-01 in a flag). Death and relog change nothing. A character over the level of a step does the steps in order; none is lost.
- **Lasting bonuses** are not stored: they are worked out from the quest state (the steps done and the picks) at login and at every equipment change, as a third source beside the worn items and the costumes. They show in the character window, have no limit and are kept in a transformation or a copy. There is **no migration**: all state is the quest's name and flags (`step`, `got`, `wait`, `part`, `boost`, `c<n>`).
- Drops: the piece and the stone of a step are quest drops of the monsters in `from` and `stoneFrom`, only while that part of the step is open and the level is reached. A start warning names a step with no `from`, or with a stone and no `stoneFrom`. The items must carry the anti-flags GIVE, SELL, SAFEBOX and MYSHOP (the quest manager checks them).
- Life at the login: the lasting bonuses are added before the saved life is restored, so a full life with a MAX_HP bonus stays full (a relog test).
- The file is refused when a step has `choices` and no `stone` (the choice is asked at the stone), or an option label longer than 30 characters or with `;`, `|` or `]`.
- Drops (old line): the quest drop of the step (default 5 % for the piece, 1 % for the stone) for the player of the quest only.

## Our choices (no public source for the numbers)
- 60 % accepted, 90 % with the elixir, 22 h wait; a step may set its own wait. Suggestions, all changeable in the file.
- The bonus is given at the Biologist when the stone is handed in (no second NPC).
- The elixir is kept through a refusal that made no roll.
- Texts are our own, PT-PT and EN, numbers in digits, no command named.

## Tests
`BiologistRulesTests` (chances, wait, bonuses from state, the file's checks), `ItemDropPersistenceTests.Biologist` (refused units), `E2E/BiologistTests` (a full step, a spoiled piece, the elixir, two at once, a relog in the wait, the bonus after relog and an equipment change, a choice).
