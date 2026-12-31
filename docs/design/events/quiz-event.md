# The quiz event (OX) (CG-13, the quiz only)

State: **built: the operator's files (section 3), open, enter, close the entry, the refusals in the hall, question, judging, skip, the prize and both
ends. Not built: the options of section 1 and the automatic run.** Kingdom war is not part of this page. The rules are the
public pages'; what they do not say is marked "no public source", what we chose is marked "our choice". Off until `Game:Quiz:Enabled`.

Pages: [English wiki, OX-Competition](https://en-wiki.metin2.gameforge.com/index.php/OX-Competition),
[German wiki, OX](https://de-wiki.metin2.gameforge.com/index.php/OX), [French wiki, OX-Competition](https://fr-wiki.metin2.gameforge.com/index.php/OX-Competition),
[Gameforge SG forum, OX Event](https://forum.metin2sg.com/thread/8081-event-ox-event/).

## 1. A run, led by staff

| Step | What happens | Source |
|---|---|---|
| Open | Staff opens it with a command. A notice to everybody | wikis |
| Enter | The entry person in the first villages takes the player to the quiz map, free, at any level, until staff closes the entry | wikis; free and any level: the English wiki says from level 1 |
| Late | Who comes after the entry closed goes to the stands and watches | English and French wikis |
| Question | Staff starts each one. Shown at 0 s; at 15 s a line "10 seconds left"; stand on **O** (yes) or **X** (no) | O and X: wikis; the times: no public source |
| Judge | Once, at 25 s, by the position the server has. The hall reads the right answer and how many are still in. At 30 s the wrong ones are moved to the stands, 20 a tick | no public source |
| Wrong | The wrong side, the strip between or neither: out, and may watch | wikis (wrong); the strip: German wiki asks to keep it clear |
| All wrong | Nobody is left; staff ends it or opens a new round | our choice |
| Prize | Staff names an item and a count; everybody still in gets the same | wikis (a game master gives the prizes) |
| End | Staff ends it; everybody goes home after 5 s. Ended by force: at once, with no prize | German wiki (back to town); 5 s: no public source |

The commands, one for each step: `/quiz open`, `close`, `question`, `skip`, `prize <item> <count>`, `confirm`, `end`, `stop` and `status`. A question is
asked only with the entry closed and none running; it can be skipped until it is judged. The question is read in the hall, and by who asked it; the answer
is not shown before the judging. `stop` ends by force.

No automatic end and no fixed number of winners: staff ends it (the German wiki says 1 to 3 winners are usual). Staff may skip a question (our choice, a
tool). Questions are drawn at random, none repeats in one event, and the list is the only limit.

**The walk to the stands** is shared out, 20 players a tick; who is out is settled for all at the judging. Until the last one stands outside, no new question
opens and no prize is offered. Who has left the hall, is leaving it or has died meanwhile is left where he is; `end` and `stop` send everybody home as
always (our choice, for the server's sake).

Measured with 200 players who all see each other and 127 of them wrong, longest tick of the walk, on a development machine busy with other work (CPU 44 to
100 %), so read the figures as rough:

| | all in one tick | 20 a tick |
|---|---|---|
| First two quizzes after a start: median (range), ms | 50 (31 to 84) | 16 (6 to 55) |
| Later ones: median (range), ms | 10 (4 to 21) | 3 (1 to 42; two of 34 above 25) |
| Most bytes sent in one tick, all players | 5,143,627 | 810,020 |

The first quizzes after a start cost more because the code is being compiled; the bytes of the whole walk are the same either way.

**The prize is checked:** the item exists, the count fits one stack (and `MaxPrizeCount`, if set), only after a judged question and with none running.
`prize` shows the item, the count, the winners and the total, and gives nothing; `confirm` gives it, and shows it again instead if the winners have changed.
Only the staff member who was shown the offer confirms it; another's `prize` replaces it, and the first is told. Who is in the hall and still in gets it,
once for each event and account, through a reward unit, and it is written down. Who has no room hears it and gets nothing then; the same prize waits, and another
`confirm` reaches only who has not had it. The paid accounts are kept by the run; one whose write has an unknown outcome counts as paid. Once also across a
restart, because no run can be taken up again after one.

**One character for each account** in the event, on by default (our choice). Staff who lead it never take part and never win (our choice: any staff account
only watches). Who is out, because he left or lost his connection and came back after the entry closed, stays out of the event. The hall takes `Places`
(200, our choice) players and watchers.

**Who leads:** the commands go by the normal command permissions: by default only the `Operator` group has them, and an operator may give them to another.

**Options, off:** a level range, one player for each address (players of one house share an
address). Also off: an automatic run by the calendar, with an empty calendar. It ends at 5 left or after 25 questions, and a question everybody gets wrong
does not count (all three our choice).

**Held always:** the list of players is emptied at every end; a stopped question never judges the next one; a place in the event is given by the server,
never by where somebody stands; no prize outside the event.

## 2. In the hall

Refused for everybody, watchers too: mounts and horses, transformation, private shops, using and dropping items, skills and hiding, fights (the German wiki
forbids these by rule), trade, since items may not be used or dropped either (our choice), duel invites, the storage and market windows (and the market's chat commands), the shop and the teleporter of a person who stands in the hall (our choice), sorting the bag, mining, fishing, return scrolls and
being pushed (our choice). Whisper and chat stay free.

## 3. The operator's files

- **Ground** (`Game:Quiz`): `Map`, `Entry` and the rectangles `AreaO`, `AreaX` and `Stands` (a list: an outer ring is four strips), in meters from the
  corner of the map. No default. An area holds its near edges and not its far ones: from `X` up to the last of the map's units before `X + Width`, and the
  same for `Y`. Checked at the start: all set, inside the map, not overlapping, the entry walkable and in neither O nor X. The map goes in `Game:Maps:Closed`
  (a warning otherwise).
- **Questions** (`quiz.json` in the data folder): `pt`, `en` and `yes` (true: O), each text one line of at most 200 characters, checked at the start.
  `content/quiz.example.json` has 10 invented examples. The answer is never sent to a client.

## 4. What it reuses

A **copy** of the map, as weddings (the way in and out, and the character saved where he came from); notices (`ChatOutcoming` NOTICE), no new packet; the
reward unit with its own `MoveReason`; for the automatic run, the calendar of the daily event. In the core (`Game.Server`), not a feature: a feature has no
copies, warps or reward unit.

## 5. Failures

- **Lost connection:** out if absent at the next judging. Back before it, he is where he was; after it, he logs in where he came from.
- **Restart:** the event is lost, nobody gets a prize, everybody logs in where he came from.
- One core: the process that has the quiz map runs it.

## 6. Branches, each with its E2E

1. The operator's files (this one; unit tests).
2. Opening and entering: the commands, the entry person, late comers, the refusals in the hall, the end by force.
3. Question and who is out: O, X, neither, skip, the stands, a lost connection.
4. The prize and the normal end.
5. Restart in the middle.
6. The automatic run, only if it stays small.
