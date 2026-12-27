# The quiz event (OX) (CG-13, the quiz only)

State: **design, nothing built.** Kingdom war is not part of this page. The rules are the public pages'; what they do not say is marked "no public source"
and carries the default proposed here (questions in section 7). Off until `Game:Quiz:Enabled`.

Pages: [English wiki, OX-Competition](https://en-wiki.metin2.gameforge.com/index.php/OX-Competition),
[German wiki, OX](https://de-wiki.metin2.gameforge.com/index.php/OX), [French wiki, OX-Competition](https://fr-wiki.metin2.gameforge.com/index.php/OX-Competition),
[Gameforge SG forum, OX Event](https://forum.metin2sg.com/thread/8081-event-ox-event/).

## 1. From opening to prizes

| Step | What happens | Source |
|---|---|---|
| Open | Staff, `/quiz open`, or the calendar. A notice to everybody, pt or en | staff: wikis; calendar: ours |
| Enter | The entry NPC (Uriel on the pages) takes the player to the quiz map, from level 1. Entry is open until the first question | wikis |
| Late | Who comes after the first question goes to the stands and watches | English and French wikis |
| Start | `EntryMinutes` (5) after opening, or `/quiz start`. With fewer than 2 players it closes with a notice | no public source |
| Question | A notice to everybody in the hall. `AnswerSeconds` (15) to stand on **O** (yes) or **X** (no) | O and X: wikis; the seconds: no public source |
| Judge | At the end of the time the server reads where each player stands. Wrong area, or neither: moved to the stands, stays to watch | wrong goes out: wikis; neither: no public source |
| All wrong | The question does not count and everybody stays | no public source |
| End | When `Winners` (5) or fewer are left after a question, or after `MaxQuestions` (25) | 5: SG forum; 25: no public source |
| Prize | Each one left gets `PrizeItem` x `PrizeCount`, once | a prize exists: wikis, SG forum; which: operator's |
| Close | A notice with the winners' names; after 60 s everybody goes back where he came from | wikis (back to town); 60 s: ours |

`/quiz stop` closes it at any time with no prize. `/quiz status` tells the step, the players and the watchers.

## 2. In the hall

The German wiki forbids by rule what the server can simply refuse there: mounts and horses, private shops, dropping and using items, transformation,
hiding (stealth, white flag) and skills. No fighting. These are refused for everybody in the hall, watchers too. Its "keep the middle strip clear" needs no
rule: standing there is neither O nor X.

## 3. The map, the questions, the prize (operator's)

- **Map:** `Game:Quiz:Map` and three rectangles in its own coordinates, `AreaO`, `AreaX`, `Stands` (a list: the outer ring is four strips), plus `Entry`.
  No default: without them the quiz does not open. The map goes in `Game:Maps:Closed`, so nobody walks or warps in.
- **Questions:** a file beside the other data files, each with `pt`, `en` and `yes` (true: O). We ship 10 invented examples. Texts of at most 200
  characters (the notice line), checked at the start. The order is drawn at each opening; none repeats in one event. The answer is never sent.
- **Prize:** `PrizeItem`, `PrizeCount`. Default 0: none, the winners are only named.

## 4. What it reuses

- A **copy** of the map, as weddings: the way in and out, and the character saved where he came from.
- The calendar of the daily event (`Days`, `Start`, `Minutes`, time zone): the rule that reads it moves to the core so both use it.
- Notices (`ChatOutcoming` NOTICE), no new packet. The reward unit, with its own `MoveReason`, so the item log names the prize.
- In the core (`Game.Server`), not a feature: it needs copies, warps and the reward unit, which features do not have.

## 5. Failures

- **Lost connection:** out of the quiz, no prize. He logs in where he came from and may return as a watcher while the hall is open.
- **Restart in the middle:** the event is gone, nobody is paid, everybody logs in where he came from. Staff opens it again. The calendar does not reopen an
  hour in which a quiz already started on this process; after a restart inside the hour it opens a new one.
- **Paid once:** prizes are given in one step at the end, to who is in the hall as a player at that moment. No room or busy: a line, no prize, and a log
  line with the player, the item and the count for the staff.
- One core: the process that has the quiz map runs it.

## 6. Branches, each with its E2E

1. Opening and entering: command, calendar, NPC, late comers, refusals in the hall, `/quiz stop`.
2. Question and who is out: the questions file, O, X, neither, all wrong, the stands.
3. The prize: winners, the end by questions, paid once, full bag.
4. Lost connection.
5. Restart in the middle.

## 7. Questions for the owner

1. How many win: 5 or fewer left (SG forum), or 1 to 3 (German wiki says "usually")? Default 5.
2. Seconds to answer and most questions: 15 and 25?
3. When everybody is wrong, does the question not count, or does the event end with no winner?
4. Which prize do we ship by default: none, or an item?
5. One character per computer in the hall (the SG forum asks one per IP)? Default: no limit, an option later.
6. Should an outdated answer be fixed by staff during the event (skip a question)? Default: no command.
7. May the calendar open it with no staff online? Default: yes.
