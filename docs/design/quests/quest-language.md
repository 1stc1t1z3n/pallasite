# The quest language

Owner: `tech-lead`. Status: **accepted**, December 2026; section 10 says what is built. The decision and what it costs: [ADR-011](../../decisions/ADR-011-quest-language.md).
The rules of the texts stay those of the [writing guide](writing-guide.md).

A quest is one text file, `content/quests/<id>.quest`. The realm's own are in `data/quests/`, and one with the id of a shipped quest replaces it whole.

```quest
// The wolves have reached the gardens. The Captain asks for 10 of them and pays when the player returns.
quest first_hunt "A Primeira Caçada" | "The First Hunt"

npc captain = 20355
monster wolf = 102

start {
    from captain
    level 5
    offer {
        captain: "Os lobos chegaram às hortas." | "The wolves have reached the gardens."
    }
}

step hunt {
    goal wolves: kill 10 wolf "Lobos" | "Wolves"
    back to captain "Voltar ao Capitão" | "Return to the Captain"

    on talk captain {
        if not done {
            captain: "Ainda faltam {left:wolves}." | "There are {left:wolves} to go."
            stop
        }
        finish {
            experience 3000
            yang 1000
        }
        captain: "Bom trabalho." | "Good work."
    }
}
```

That is a whole quest: who gives it, what it asks, what is said, what it pays. The panel, the arrow, the counter, the question "Accept / Not now", the saved
progress and the refusals (full bag, busy) are the engine's.

## 1. The idea

**The first rule: a script is mostly written by an AI, and a person must be able to read it and change it without a manual.** Every other choice on this page answers to it:

- **Who speaks stands before the line**, as in a play: `captain: "Bom trabalho." | "Good work."`
- **One way to write each thing**, one statement on a line, whole words. `npc` is the one short form, because every player says it.
- **Names, not numbers.** The number of a person, a monster or an item is written once, at the top. The check and the summary print the realm's own name beside it, so that a wrong number is seen by reading.
- **Every script looks the same.** `--format-quests` sets the spaces and the lines, whoever wrote it.
- **The file begins with a comment** that says in plain words what the quest does. Without it the check warns.
- **A summary in Portuguese or English** (who, level, steps, prizes) is printed from what was compiled, not from the comment: a person can review what an AI wrote without reading the script.
- **A fault is a sentence for somebody who does not program**: what is wrong, where, and what was probably meant.

How a quest works:

- **A quest is a list of named steps, and a player is in one of them.** Its name is what the database keeps.
- **A step has goals** (what the panel shows and the engine counts) **and events** (`on talk`, `on arrive`, ...).
- **An event runs from top to bottom and ends.** Only a `talk` waits, and only for the player's own answer.
- **A talk is never saved half way.** Who leaves in the middle of one begins that talk again; what a step, a goal or a saved variable holds is kept.

## 2. How it looks, and why braces

One statement on a line; its first word says what it is. `{` ends the line that opens a block and `}` stands on a line of its own (or before `else` and `otherwise`). `//` begins a comment. Names are lower case letters, digits and `_`, up to 24.
There are no semicolons. A line may go on after `|` or a comma.

Blocks by indentation look a little cleaner, and we do not choose them: a line pasted one level too far to the left silently leaves its `if`, a tab among spaces
changes the meaning, and here that can mean a reward outside its condition. With braces a mistake is a fault with a line number, every editor folds and matches them with no
work of ours, and the owner already reads them in C#.

**Texts.** `"português" | "english"`, always in that order, both needed. The marks of the quest texts work as today with the script's own names: `{item:claw}`,
`{monster:wolf|Lobos}`, `{npc:captain}`, `{key:skills}`, `*strong*`; new are `{left:wolves}` (how many remain, or the time left of a `time`) and `{name}` (a
variable or a text of the script). A text may have a name, `text wait = "..." | "..."`, and be used by that name: `captain: wait`. A text of the texts file is `@captain.1`, and `@captain.1 "..." | "..."`
gives a text and its key together: the realm's `<id>.json` can then replace just that line, as today.

## 3. The words

### 3.1 At the top of the file

| Word | Example | Meaning |
|---|---|---|
| `quest` | `quest sino_03 "..." \| "..."` | The id (the name of the file) and the title. First line |
| `npc`, `monster`, `item` | `monster prey = 105, 109` | A name for a number of the tables. A monster may be several kinds, and a person have several numbers (another guardian in each kingdom) |
| `boss` | `boss old_grey = 107` | A monster that this quest puts in the world itself (3.6). An ordinary 107 is not `old_grey` |
| `place` | `place mill = "old_mill"` | A place by its name in the realm's options (`Game:Quests:Places`: map, x, y, radius, whether a quest may move a player there). A script never holds a coordinate |
| `period` | `period feast = "halloween"` | A period by its name in the options (`Game:Periods:Dates`), at most 8 (3.10). A script never holds a date |
| `server` | `server bells = "sino_tocado_{kingdom}"` | A number of the whole server. `shared` at the end when another script adds to it too: without it in both, the server does not start |
| `text` | `text wait = "..." \| "..."` | A text used more than once |
| `by` | `item helmet = by class { warrior 12200 ... }` | In an `item` or a `text`: a value for each case. An `item` has `by class`, a `text` has `by class` or `by kingdom` (with `else` for who has none), a `monster` has `by level` (`to 12`, `to 15`, `above`), and `{monster:prey}` in a text names the ones of the round. Every case must be there. In an item, `ninja 1003, path b 2003` is another one for who is on that path |
| `saved` | `saved tries number 0 to 9` | A variable that is kept (3.3) |
| `counter`, `full`, `busy` | `busy "..." \| "..."` | The counter of the quest page; what is said with a full bag, and when the player cannot do it now. Without them, the server's own lines |
| `piece`, `use` | `use "common"` | Reusable pieces (3.7) |

### 3.2 `start`: who gives it, and when

| Word | Meaning |
|---|---|
| `from captain` | This person offers it |
| `by itself` | Instead of a person, once the player has the level and all else the start asks. The offer waits as a line of the quest page and opens when he clicks it: no window ever opens in the middle of a fight. Done once. **Built** |
| `on use scroll, book` | Instead of a person: using one of these items begins the quest, and one of it goes in the same write as the first step, after the `offer` when there is one. With `repeats` the quest may pay yang and experience (3.11). **Built** |
| `on kill wolf chance 2%`, `on login`, `on arrive mill` | Instead of a person. The offer then waits as a line of the quest page and opens when the player clicks it: no window ever opens in the middle of a fight |
| `level 5`, `level 5 to 20`, `level 10 otherwise "..." \| "..."` | `otherwise`: what the person answers to a player under it. Without it he says nothing |
| `class ninja, sura`, `kingdom shinsoo`, `after sino_02` | Who may have it. `after` takes several quests |
| `if bells >= 100` | Any condition of 3.4 |
| `once` (the default), `daily "..." \| "..."` | Daily: open again at the daily reset. The text is said until then |
| `during feast`, `during feast and 3 days after`, `each time "..." \| "..."` | A quest of a season: offered while the period is on, once in each (3.10) |
| `repeats` | Open again as soon as it ends. No yang, no experience, no `pay`; anything else only with a `take` in the same `finish`, and its items are worth no more at a shop than what that `finish` takes |
| `offer { }` | What is said before the question. `accept`, `refuse` and `refused` with a text replace the server's "Accept", "Not now" and its answer to a refusal |
| `on accept { }` | Optional. Without it the quest enters its first step |

What the offer asked is asked again when the player accepts.

### 3.3 Variables

| Written | Holds |
|---|---|
| `saved tries number 0 to 9` | A whole number, held to its limits |
| `saved warned yes or no` | |
| `saved way one of force = 1, bait = 2` | A choice. The numbers are written because they are what is saved: words can be moved and renamed, numbers not |
| `saved ready_at time` | A moment, on the server's clock, that runs while the player is away |
| `let lucky = chance 60%` | Not saved: ends with the event |

`set way to bait`, `add 1 to tries`, `set ready_at to now + 22 hours`, `forget tries`. A variable never set is 0, `no` or `none`. There is no other arithmetic.

### 3.4 `if`

`if way is bait and level >= 20 { ... } else if ... { ... } else { ... }`, with `and`, `or`, `not`, `is`, `is not`, `<`, `<=`, `>`, `>=`. `and` binds before `or`; brackets are allowed.

What can be asked: variables and server numbers; `level`, `class`, `kingdom`, `skill_path` (`none`, `a`, `b`), `path_point` (a point in a skill of his path), `party_size`, `now`;
`done` (all goals of the step), `done wolves` (one of them); `has 3 claw`, `wears helmet`; `quest sino_02 is done`; `near mill`; `feast is on` (a period, 3.10). The table is closed.

### 3.5 Steps, goals and events

```
step hunt was wolves_hunt { ... }
```

`was` names what the step was called in an older version (section 5). A step holds:

| Word | Meaning |
|---|---|
| `goal wolves: kill 15 wolf "Lobos" \| "Wolves"` | Also `kill 1 stone with party of 2`, `kill 20 archer alone` (only for who did most of the damage, below), `kill 5 imp even called` |
| `goal claws: bring 5 claw to smith "..."` | Dragged onto the person. Taken and counted in one write unit |
| `goal seen: arrive mill, bridge in order mounted "..."` | One place or several, in any order or `in order`; `mounted`: only in the saddle, also for a `kill`. Also `level 30`, `use scroll`, `buy potion`, `wear helmet`, `raise skill`, `finish duel level 10 other account` (won or lost)``, `wait 2 hours` |
| `goal claws: hand 5 claw to smith "..."` | Looks like `bring` in the panel, but `on hand claw to smith { }` says what happens, and raises the count |
| `goal got: count 3 "..."` | A counter that the script raises (`add 1 to got`) |
| `goal talk captain "..."` | No name and no count: the line of the panel and the arrow. The event of that person takes it from there |
| `back to captain "..." \| "..."` | Once all goals are done: the last line of the panel and the arrow |
| `letter "..." \| "..."` | What a click on the quest page says in this step |
| `note "..." \| "..." if now < ready_at` | A line of the panel that is there while something is so |
| `drop claw from tiger, boar 20% up to 5` | Falls only for this player, in this step, while he holds fewer. The item is bound to him, unless the line ends in `tradeable` |
| `drop wax from wolf 20% up to 5 during feast` | The same, only while the period is on (3.10). Never `tradeable` |
| `limit 10 minutes "Tempo" \| "Time" { ... }` | A time limit with its clock in the quest page. Saved as a moment: a relog does not stop it. The block runs when it ends |
| `on <event> { }` | `talk npc`, `hand item to npc` (dragged onto the person; nothing is taken but what the event takes), `arrive place`, `kill monster`, `use item`, `login`, `level up`, `path chosen`, `lost boss`, `done`, and what ends a ride: `dismount`, `placed` (the server put him somewhere, a map change included), `logout`. Several with `or`: `on talk woman or talk smith`. On the guard of a dungeon, a step under way with an `on talk` has the click of who is outside; once that talk was had, the entrance is offered beside it. No quest begins with a guard |
| `steps hunt, road { on done { } }` | The same events for several steps. Only `on` blocks, and a step's own one of the same kind is a fault, never a silent choice |

**A quest item of two quests of a chain** (`docs/design/quests/quests-from-files.md`): pieces kept from the earlier quest count for the later one, so a drop's `up to` should not be above what the quest takes. That the two are never open at once rests on `after` being looked at when a quest is offered.

**Who a kill with `alone` counts for:** the one player who did most of the damage, a Metin stone included. He is the owner of the drops (`docs/design/combat/damage-split.md`), found once for each kill, so the same holds for both: a party's damage is not added up; of two with
as much it is the one who hit first; who is dead, gone, on another map or more than 50 m away is passed over for the next one, and who struck last always counts as there. A goal without `alone` is as before: who struck last and his party near, and a stone for each group with
5% of the damage. When the biggest damager is neither of these he is told by himself, and only his `alone` goals hear it. It adds one comparison to a kill, and allocates nothing.

Several goals are done side by side in any order. Entering a step puts its goals at 0, in the same write as the step. `on done` runs once all goals are done, and again
at the next login if the server stopped before the quest moved on.

### 3.5.1 Hunts: many small quests in one file

`hunt 7: kill 10 boar or 5 wolf { yang 100 }` stands in the place of steps. A row of them is one quest, so one row of the saved state and one hunt at a time, which gives the order for
nothing. Each kind he may choose is a step with one goal (`hunt_7_boar`), so his choice is the step he is saved in. The payment is a `finish` that goes back to the start, and in the same
write it saves the level of the hunt (`paid_level`). The next one is the first hunt above it. 64 in a file, as there are 64 steps. The hunts have no events: what needs one is a quest
of its own.

### 3.6 What an event does

| Word | Meaning |
|---|---|
| `captain: text` | The person says a line. In a talk it is the person the player is talking to: another one is a fault. A text breaks itself into lines of 50 letters and pages of six lines, 600 letters at most; `{p}` begins a line, `page` a page |
| `tell text` | A line that nobody says: what the player sees or notices |
| `choose { option text { ... } }` | Two to five options. `option text if condition { }` hides one. The last one is what Esc answers, so it must change nothing |
| `again` | Inside an option: asks the same question again, after the player reads. At most 20 answers in one talk |
| `go hunt` | Enters a step and ends the event. `go hunt and talk` goes on at once with what the same person says in that step |
| `stop` | Ends the event |
| `let lucky = chance 60%` | Rolls once and keeps the answer for this event: `if lucky { ... }`. Also `chance 60%, or 90% if helped` |
| `pick { 50% { } 30% { } 20% { } }` | One of them. The sum must be 100 |
| `finish { }` | Ends the quest and pays: `experience 3000`, `experience 5% of missing`, `experience 5% of level 20`, `yang 3000`, `yang 2000 to 4000` (drawn), `item 5 potion`, `item 1 bow for ninja path b`, `bonus life 100` (a lasting one, from a closed list of plain names), `add 1 to bells`, `notice text` |
| `boost attack 50 for 30 minutes` | In `finish` and `pay`: a bonus of `bonus`'s names for a time, 24 hours at most. A new one of the same name replaces the old. Allowed by `Limits:TimedBonuses`, empty as it comes (our choice) |
| `pay helmet { }` | The same in the middle, **once ever**: its name is the saved mark `paid_helmet`. `saved as` gives the mark another name, `was` says how the payment was called before |
| `together { }` | Changes with no payment that must hold together: `take 1 claw`, `set`, `add`, `go`. All or nothing |
| `spawn old_grey at mill for 10 minutes with 60% life` | The quest's own boss (section 4). While his stands, does nothing |
| `move to mill` | Only to a place whose option allows it, and never in a fight, a trade, a shop, a duel or a dungeon |
| `open skill_path window`, `set skill_path to a` | The one choice of the character a quest may make, once, as the engine allows it |

`finish`, `pay`, `together`, `spawn`, `move`, `open` and `set skill_path` can be refused. Then nothing of them happened, and `otherwise { }` after them says what to do. Without it the player reads `full` or `busy`, and
the event ends there: no line after a refused `finish` is ever said.

**What an event changes is saved together.** `set`, `add`, `forget` and `go` are kept until the event ends, asks something or pays, and are then one change of the saved state: never the new step without its variables.

**Outside a talk** (a kill, an arrival, a time limit) both kinds of line are chat lines, as today: no window opens by itself. `choose` there is a fault.

**After each answer the engine looks again** before anything changes: he is alive, near the person, in the same step and not on his way out. For `set skill_path`, which is for ever, nothing else may be open either (a trade, a shop, a window). If not, he reads `busy`. No script has to remember it.

A quest does not hear what it does itself: `set skill_path` in a script does not raise its own `on path chosen`.

### 3.7 Pieces

```
piece not_yet(what_is_left) {
    captain: "Ainda não acabaste." | "You are not done yet."
    captain: what_is_left
}
```

Called as `not_yet(wait)`. A piece takes up to four names, numbers or texts, returns nothing and holds what an event holds. `use "common"` reads `quests/shared/common.pieces`, a file of pieces and
texts. **Pieces are copied into the place that calls them when the file is compiled**: no calls while it runs, so no recursion (a circle is a fault) and the length of an event stays countable.
The hash in the log of a quest covers the files it uses.

### 3.8 What stays C#

**Whatever a player sees as a quest becomes a script**, the ones that are C# classes today too (section 11). What stays C# are the services that only happen to be built as a quest class, and what needs a loop over the world or a state that is
not one player's: waves, floors and keys of a dungeon, events for a whole map, rankings, the marriage of two players.

### 3.9 Grammar

```
file       = quest-line { declaration | start | step | piece }
text       = [ key ] string "|" string | key | name            key = "@" word { "." word }
block      = "{" { statement } "}"
statement  = npc ":" text | first-word { argument } [ block ] [ "else" ( block | if ) | "otherwise" block ]
condition  = and { "or" and }      and = not { "and" not }     not = [ "not" ] ( compare | fact | "(" condition ")" )
duration   = number ( "second" | "minute" | "hour" | "day" ) [ "s" ]
```

The arguments of each first word are those of the tables above. Whoever writes a quest does not need
this page: [writing-quests.md](../../guide/guides/writing-quests.md) has a first quest line by line, the words in one table and three more examples, and a test compiles them (PR 1).

### 3.10 Quests of a season

**Built.** The realm's options have named periods (`Game:Periods:Dates`: a name with a start and an end). A script names a period and never holds a date, as it never
holds a coordinate: the same script serves every year, and the operator changes the dates.

```
// The lanterns of the feast. The period 'halloween' and its dates are in the options of the realm.
quest night_lanterns "As Lanternas da Vila" | "The Village Lanterns"

npc guard = 20354
monster wolf = 102
item wax = 30028
item potion = 27001
period feast = "halloween"

start {
    from guard
    level 10
    during feast and 3 days after
    each time "Este ano já tens a tua parte feita." | "You have done your part for this year."
    offer {
        guard: "As lanternas estão quase sem cera. Trazes-me {count:pieces} pedaços? Os lobos roubaram-na." | "The lanterns are almost out of wax. Will you bring me {count:pieces} pieces? The wolves stole it."
    }
}

step gather {
    goal pieces: bring 5 wax to guard "Cera para o Guarda" | "Wax for the Guard"
    drop wax from wolf 20% up to 5 during feast
    note "A festa acaba em {left:feast}" | "The feast ends in {left:feast}" if feast is on

    on talk guard {
        if done {
            finish {
                yang 5000
                item 5 potion
            }
            guard: "Esta noite ninguém anda às escuras." | "Nobody walks in the dark tonight."
        } else if feast is on {
            guard: "Ainda faltam {left:pieces}." | "There are {left:pieces} to go."
        } else {
            guard: "A festa acabou e os lobos já não têm cera. Se tens a que falta, ainda a aceito." | "The feast is over and the wolves have no more wax. If you have what is missing, I still take it."
        }
    }
}
```

| Word | Meaning |
|---|---|
| `period feast = "halloween"` | At the top: a name for a period of the options, as `place` is one for a place. In capitals or not, as there |
| `during feast` | In `start`: offered only while the period is on. The arrow, the talk and the line of a quest that comes `by itself` are there from its start and gone at its end (looked at once a second, as today). Accepting asks again, so a page left open over the end begins nothing. `otherwise "..." \| "..."` after it is what the person says outside, as after `level` |
| `during feast and 3 days after` | The same, and whoever is still in the middle three days after the end is out of it. Also in `hours` |
| `each time "..." \| "..."` | In the place of `once`: once in each period, so again next year. The text, which may be left out, is what he reads until then. `daily` with `during` is instead a quest of each day of the feast |
| `drop wax from wolf 20% up to 5 during feast` | Falls only while the period is on, whatever the step still allows |
| `if feast is on`, `{left:feast}` | A condition as any other, and how long the period still lasts |

**Who is in the middle at the end keeps his quest.** The period closes the door, not the room: what he did counts, he may hand in what he holds and he is paid. Nobody loses an evening's work to a
clock he was not shown. That alone leaves someone with 3 pieces of wax in a quest that he cannot end, with a line in his quest page all year. So a quest may close with `and 3 days after`: then he is
as if he had not begun (`go start`), and reads one line of the server that says so. It is the time of a `limit`, for the whole quest: it goes on while he is away, it is looked at once a second, when he comes back and before
anything counts or is paid, and a payment that was already asked for is finished. What a `pay` on the way gave stays given.

**What he gathered stays his, and only his.** The classic feasts took nothing out of a bag when they ended, so nothing is taken here either: what is left counts next year, up to what the goal asks.
That is fair only while it is his own work. So in a quest of a period that may be begun in the next one too (`each time`, `daily`, or with `and 3 days after`) the item of a `bring` or `hand` goal must be one that
is bound to its owner: a drop of the quest itself, which the server binds, or an item that the realm's table does not let be given, laid on the ground, sold, stored or put in a private shop, the same five as for a quest's drop. Another one is a fault of the check: somebody could buy a year's feast in January.
A bound item that a shop sells, or that a drop table, a chest or a craft names, is a warning: he can gather it himself before the period. What falls only in the period of the quest (`Game:Periods:Drops`) is not.
A `drop ... during` is never `tradeable`. A quest that `repeats` is free of this rule: it only changes thing for thing, as the exchanges of the classic feasts did, and there an item that everybody finds and trades is what is meant.

**Hunts** (3.5.1) take `during` too, in their `start`, for the whole row: a hunt that was chosen is finished as above, and the next one does not come once the period is over.

**Once in each period** saves the moment he accepted (`round_at`). The round is an old one when the period, as the options have it now, began after that moment. Only then is a finished quest
offered again, and only then are the payments on the way open again: who gives up and accepts once more in the same period is not paid them twice. When he accepted, the payments that open and the step he goes to are
one change of the saved state, so they are written together or not at all. So moving the *end* opens nothing, a restart opens
nothing, and next year's dates open it. Moving the *start* to after somebody accepted does open it for him: the page of the options says so. The start of the server does not: it would have to read
what every player saved, and a time from before the start is also what last year's players have. Who is still in the middle of last year's round goes on with it. Whoever did the quest, or was in it, before the script said
`each time` counts as having accepted when he next comes in.

**One reading of the clock.** Everything an event asks (is the period on, is the time over, `now`) and everything it saves comes from one reading, made when it begins and again after each answer he gives. So accepting in the last
second counts, whatever the writing takes, and what is answered after the end is asked again: a page left open, of the offer or of a question in `on accept`, begins nothing, and he reads that it is no longer to be had.

**The limits** of `each time` are those of a `daily` quest for one round. In a period shorter than a day they shrink with it, because an operator may set the next one for the same day: in a period of 6 hours a round
gives at most a quarter of `MaxYangDaily` and of `MaxExperiencePercentDaily`. In a longer one they do not grow. So nothing gets looser than in a daily quest.

**The dates are the same everywhere.** Each game process reads its own options and its own clock, so they must have the same dates and synchronised clocks, or a quest is open on one and shut on the other. A clock that jumps ahead ends a period early, and
who is past the days of grace is out: the server writes a warning when its clock moves by a minute or more against the time that passed.

**A drop for the quest or for everybody.** `drop ... during` falls only for who is in the step and is bound to him. An item that everybody may find is a drop of the period itself (`Game:Periods:Drops`), and the
script only has the `bring`. One item cannot be both: the check already refuses a quest drop that the realm drops too, and the drops of the periods are among those.

**What the check says.** At the start and in `--check-quests` with the realm's options, as for places:

- a period that the options do not have, with the names they have: it stops the start. So a period of last year stays in the options with its old dates: the quest rests, and is no fault;
- `each time` without `during`, or together with `once`, `daily` or `repeats`, or in a quest of hunts;
- an item of a goal that is not bound to its owner, as above, and a `drop ... during` that is `tradeable`;
- an item of a goal that can be had all year, as above: a warning. `--check-quests` says it of what is only sold when it has `--data`, where it reads the shops;
- a step that needs a `drop ... during` to be done, in a quest that has no `after`: a warning, because at the end somebody stays in it for good.

No shipped quest names a period, because no period is configured by default and an unknown one stops the start. The example is for the guide.

**What it takes.** The start and the end of each period are read once, at the start of the server. A kill looks its period up by name (one read of a dictionary) and compares two numbers with the clock, only for a drop that has `during`, of a monster it falls from, for who is in its step. It allocates nothing. One time more is saved
(`round_at`), and only by `each time`. In `--play-quest` a period is on until `period feast over`; `period feast on` begins the next one, so a second year can be tried. `--all-ways` goes through all of it: the period, its end, the end of the days of grace and the next period.

### 3.11 Missions from a book

A mission book is an item that a monster drops. Whoever uses it gets one hunt, drawn from the list of that book; the book is gone, and at the end he is paid. A public page of the classic game describes them
([German wiki](https://de-wiki.metin2.gameforge.com/index.php/Missionsb%C3%BCcherquests), its state of November 2009): right-click, one mission at random, and a prize of experience, yang or an item. What it does not say is our choice: equal chances, no limit a
day, one mission at a time over all the books, a kill counts for who did most of the damage, and giving up loses the book.

```
// The mission books. The prizes and the items stand for what the realm decides.
quest mission_books "Livro de Missão" | "Mission Book"

item easy = 50307
item normal = 50308
item potion = 27001
item claw = 30028

monster blue_wolf = 104
monster alpha_blue_wolf = 105
monster grey_wolf = 106
monster alpha_grey_wolf = 107
monster boar = 108
monster red_boar = 109
monster bear = 110
monster grizzly = 111
monster black_bear = 112
monster tiger = 114
monster metin_sorrow = 8001
monster metin_combat = 8002
monster metin_battle = 8003
monster metin_greed = 8004
monster oath_commander = 304
monster orc = 631
monster orc_scout = 632
monster metin_black = 8005

start {
    on use easy, normal
    repeats
}

hunts easy alone {
    kill 35 grey_wolf
    kill 30 alpha_grey_wolf
    kill 35 blue_wolf and 25 alpha_blue_wolf
    kill 25 black_bear and 25 grizzly
    kill 25 tiger and 30 bear
    kill 40 boar
    kill 30 red_boar
    kill 2 metin_sorrow
    kill 3 metin_combat
    kill 2 metin_battle
    kill 2 metin_greed
    finish {
        pick 2, or all 10% {
            experience 5000 or 10000 or 20000 or 30000 or 65000
            yang 4000 or 6000 or 8000 or 12000 or 18000
            item 1 claw or 5 potion
        }
    }
}

hunts normal alone {
    kill 20 oath_commander
    kill 30 orc and 30 orc_scout
    kill 2 metin_black
    finish {
        pick 2, or all 10% {
            experience 20000 or 40000 or 50000 or 60000 or 87000
            yang 8000 or 12000 or 16000 or 24000 or 36500
            item 2 claw or 10 potion
        }
    }
}
```

**The words.** One is new, `hunts`. `on use` and `pick` were on this page already; the rest is `or` and `and` in new places.

| Word | Meaning |
|---|---|
| `on use easy, normal` | In `start`, in the place of `from`: using the item begins the quest and takes the item. Without an `offer` nothing is asked; with one, the item is taken when he accepts. It also serves a quest with ordinary steps |
| `repeats` with `on use` | May pay yang and experience: the item is what each round costs |
| `hunts easy { }` | A list, one hunt on a line. One is drawn, each as likely. `alone` after the name holds for all of them. A line may ask for two kinds with `and`. The one `finish` of the block pays any of them |
| `pick 2, or all 10% { }` | In a `finish`: each line is a part of the prize. Two of them are drawn, each pair as likely; one time in ten he gets all |
| `experience 5000 or 10000`, `yang 2000 or 4000`, `item 1 claw or 5 potion` | One of them, each as likely. A number written twice is twice as likely |

**Who a kill counts for.** Every hunt here says `alone`: the one player who did most of the damage (3.5).

**The use of the book** is one write: the item out of the bag, the step of the hunt that was drawn, its counts at 0 and the draw of the prize. After a crash or a logout at that moment he has the book, or the hunt, never both and never neither. When it cannot be
done now (a trade is open, he is dead) nothing changes and he keeps the book. A line of the chat says which hunt it is, and it stands in his quest page.

**A second book** is refused while he has a hunt, whichever book it is, and stays in his bag: "Já tens uma missão. Acaba-a ou desiste dela primeiro." All the books stand in one script, so its one saved step is what holds this; there is no lock to forget.

**Giving up** needs no word: every hunt from an item can be given up. A click on it in the quest page shows how far he is and asks, "Desistir" and "Continuar"; then once more, because the book is lost. Closing the window goes on with the hunt. He may use the next book at once.

**The prize is drawn when the book is used, and saved.** One number (`roll`) is saved in the write that begins the hunt, and all that the prize draws is worked out of it. So a prize that cannot be paid now is the same prize later:

- **A full bag**, or more yang than he may hold: nothing is paid and nothing is lost. The hunt stays, done, he reads that the prize waits for him, with the same words for both reasons, and a click on it in the quest page, or his next login, pays it. All of it or nothing: no experience first and the item later.
- Coming back with a full bag, a logout or a crash draws nothing again, and there is no better moment to finish.
- He does not see the prize before: no page shows it. While it waits he reads that he cannot take it now, not what it is.
- The hunts of the levels (3.5.1) keep their own rule, where each try draws again.

**Limits, with no limit a day.**

- *One prize.* All that one item can pay, with what a shop pays for the items, is held to `MaxYang` as one sum: a round has one `finish` and no `pay`, and of a `pick` all its parts count at their highest. The experience is held to `MaxExperience`, or a part of a level to `MaxExperiencePercent`; the items to theirs. `MaxYangDaily` is not used: it is for what comes back by itself every day.
- *Many prizes.* What holds them is that each costs an item, so the check looks at where the item comes from. It is an error when a shop of the realm sells it, when a craft makes it (brewing, a smith, the Alchemist), or when a quest that can be done again gives it, this one too: that would be yang without an end. A quest that is done once may give one.
  It is a warning when a shop pays more for the item than the quest gives for it, where that is only yang and items: everybody would sell it. It is one too when the item also comes from a chest, a dungeon's prize or a period's drop: allowed, but each is one more prize.
- *How many fall* is the operator's number, in the drop tables, and no check can judge it. `--describe-quests` therefore says what each book pays **on average**: "easy: 11 hunts, about 18200 experience and 6720 yang, an item 7 times in 10". Times the books that fall in a day, that is the yang that the books make.
- There is no lowest level by itself. `level 10 otherwise "..." | "..."` in `start` sets one: below it the book is refused and kept.

**What the check says** besides: a name in `on use` without a `hunts` of it, or the other way round; `pick` of as many parts as there are, or more; `pick` outside such a `finish`; two items of one script, or of two, that begin a quest with the same item; an item that has a use of its own
(a warning, as today).

**An edited script.** The hunt is saved by its monsters (`hunt_easy_grey_wolf`), not by its place in the list, so lines may be added and moved. Whoever is in a hunt that is taken out is free of it, and his book is lost: leave the line in, or tell the players. Another line in a `pick`, or another `or`, changes what a saved number draws. Other numbers in
a prize hold for the hunts that are running too.

**Costs.** No packet, table or option is new. Three numbers more are saved for each player who has a hunt. Each line is one of the steps of a script, 64 at most. That number is looked at only when the script is read, so it was raised from 48 to have room for the 55 hunts that the page above lists for the four books. Who did most of the damage costs nothing more (3.5).

**What the tests hold.** Each hunt and each pair of parts comes as often as it should, over a fixed row of draws; the average of `--describe-quests` against that row; the book and the hunt in one write, two uses in one tick; a book in an open trade; the second book kept; giving up and
the next book at once; closing the window goes on; a last kill with a full bag, then a logout, room and a click: the same prize, once; most of the damage against the last blow, with and without a party, and at a stone; a shop that sells the book. E2E: a bot finds a book, uses it, hunts, is paid, and uses the next.

## 4. Safety

**What a script can reach.** Only the words above. It has no files, no network, no database, no reflection, no command, no other player, no packet. There is nothing to close because nothing is open.

**Time on the tick.**

| Guard | Value |
|---|---|
| The longest way through one event, questions, pieces, `go ... and talk` and the `on done` it leads to included, counted when compiled | 200 actions, or the file is refused |
| The same count while it runs, from one answer of the player to the next, as a fuse | 200: the event ends and what it had not saved is dropped, one line in the log names the quest and the line; a payment is never cut in two |
| Steps entered in one event (`go`, then `on done`, then `go` ...) | 4, and the count above assumes all of them |
| File, steps, goals in a step, events in a step, blocks inside blocks | 64 KB, 64, 6, 12, 8 |
| Words of one line, and of the whole script, with what the pieces are given filled in (counted before it is copied) | 400, 200 000 |

**The hot path.** Monsters asked for are compiled to one table: a kill first asks one bit (does any quest of his listen to kills), then the table. A kill that no quest asks for allocates nothing, and neither does an event that
only decides. A kill that **counts** costs what it costs today: the copy of the quest's few flags for the save queue. That is not zero, and this page does not claim it. PR 3 measures it, and if it shows, the copy is made once a tick.
Names are resolved to indexes when the file is compiled. A period is the one word that is looked up while the game runs (3.10).

**Rewards.**

- Items, yang, experience and bonuses exist only inside `finish` and `pay`. Each is one `GrantAsync`: the payment, the new step, the variables and the server's numbers are written together or not at all.
- The mark is checked and set in the same unit. After a crash, a relog, two answers at once or a script edited later, a `pay` that was paid does not pay again: its payment is skipped, and the `set` and `go` lines in it still run so that nobody is stuck. A finished quest is `done`, or `rest` until tomorrow; a new daily round takes the marks of the last one away in the unit that begins it.
- Amounts are written as numbers, never computed, so the check knows the most a quest can give on any way through it and holds it to `Game:Quests:Limits` (yang, experience, items, the never-given list, the daily total). `bonus` has a limit of its own, `LastingBonuses`: a name and its highest value over all the scripts together, and empty, so none, until the realm fills it. The bonus is never saved: it follows from the mark of its payment, at every login and every change of the equipment, so its quest is done once and a `finish` that gives one has a name.
- A chance that pays on one side and changes nothing on the other can be tried for ever by talking again: `free_retry`, an error.

**The quest's own boss.** Belongs to the player who called it: only he and his party can hurt it. It counts as *called*: no loot, no experience, and no other quest counts it. One for each player and quest; the realm has a most for all together (`MaxQuestBosses`, 50) and the
script reads a refusal in `otherwise`. It goes when its time ends, when its owner dies, leaves the map or the game, or when he leaves the step; `on lost` then runs, unless he killed it. It is not saved: after a restart the player calls it again, and the time limit has kept running.

**Files.** Read only from the quests' folder, with the shared safe reading of the content files (size, strict UTF-8, no links out, no control characters).

## 5. An edited script and the players in the middle

| Change | What happens to a player in the middle |
|---|---|
| Texts, rewards, order of steps, new steps, new branches | He goes on from his step |
| A goal asks for fewer or more | His count stays: he may be done at once, or has more to do |
| A step or a variable has a new name | `step hunt was wolves_hunt`, `saved tries number 0 to 9 was attempts`: read under the old name, saved under the new |
| A step is gone and nothing says `was` | The log says it once, with the quest and the step, and the quest is **offered to him again** from the start. The marks of what was paid stay, so nothing is paid twice. This is saved with his next change of the quest: a script put right before that finds him in his step |
| A payment has a new name | `pay helmet was old_helmet` keeps the mark (`was saved as old_mark` when it had a name of its own). An old name that is still used in the script is refused. `was paid when step > 1 and c2 is 1`: it had no mark, and these saved numbers told it; they are asked once, at the login, and go. Without it the payment is another one, and the check says so against the older folder |
| A variable changes its type, or a choice changes the number of a word | Cannot be seen in the file alone, so the check compares with the version before (below): an error. Use a new name |
| A saved number is outside its new limits, or a choice no longer has it | Held to the limits; `none` |

The check compares names with an older folder (`--shipped`, as today). The server does better: at the start it asks the database once which steps of each quest have players in them, and
warns with the count: `mill_wolf: 12 players are in the step 'chase', which the script does not have. Add 'was chase' to a step.`

**Saved names in use**: at most 64 for a quest, and 1024 for a player over all his quests. Counters stay after a quest ends (the tests of today's quests ask for it), so the check adds what all quests leave behind and warns from 200; `forget` in a `finish` frees them.

## 6. Faults

As today: **every fault of every file at once**, at the start and in `--check-quests`, up to the 100 the shared report keeps. New are the line, the column and what was probably meant. After a fault the parser goes on at the next line or the closing brace, so one mistake does not hide the others, and a fault that follows from another is not reported.

```
mill_wolf.quest, line 41, column 12: there is no person called 'captian' in this quest. Did you mean 'captain'?
mill_wolf.quest, line 58, column 9: the Portuguese text is 611 letters long. A text of a talk has room for 600.
mill_wolf.quest, line 73, column 1: a player who enters the step 'hunt' can never leave it. Add a 'go' or a 'finish'.
mill_wolf.quest, line 90, column 17: this prize gives 120000 yang. This realm allows 100000 (Game:Quests:Limits:MaxYang).
```

Beside syntax and names, the check finds: a step nothing enters or nothing leaves; a circle of steps that always goes round without the player doing anything; a goal without a line for the panel; a text missing in a language, too long, or that names a command; `choose` where nobody talks; a reward outside `finish` and `pay`; two payments with one name; an option for Esc that changes something; a `limit` or a boss with no way back; a circle of `after`; two quests that overlap on one person; and, with `--data`, every item, monster, NPC and place.
A shipped quest that names what a realm does not have is left out with one line in the log, as today.

## 7. What came before, and how it moved

1. **Only scripts are read.** While the quests moved, a JSON quest and a script ran side by side. Now a `<id>.quest.json` in the folder stops the start, with its name and the page that says how to write it as a script. The texts files stay for `@keys` and for the other texts with a name (title, counter, letter, goal, `text`); a text with no name has its line and column for a key, which moves, so a texts file that uses one is refused. A script runs in one class, `ScriptQuest`, on the same base class as the quests of code, so dialogs, letters, arrows, drops, timers and `CompleteAsync` are the ones of today.
2. **No command converts a file.** One was planned (`--convert-quests`). The few quests there were moved by hand, better written than a command would have left them, and [writing-quests.md](../../guide/guides/writing-quests.md) says field by field where each thing goes.
3. **One quest for each move.** The names of steps and flags are the same words, so there is no migration. The proof is what ADR-010 asked: the E2E tests of the quest pass with their assertions unchanged (only the helper that says which file to load finds the new one), and so does the test that plays on from every state the old version saved.
4. **When the last one moved, JSON went**: the parser, the definitions, the step kinds and the class that ran them are deleted. JSON does not stay as a compiled form: a script compiles in milliseconds at the start, and a generated file beside its source can only disagree with it.

## 8. Tools

- **`--check-quests <folder|file> [--data <folder>]`**: exists, learns scripts. `--text` gives the lines above, for a person and for the editor; JSON stays the default and has the stable codes (`unknown_name`, `text_too_long`, `dead_end`, `over_limit`). With `--data` it prints each number of the top of the file with the realm's name of it.
- **`--format-quests <folder|file>`**: writes every script in the one form (four spaces, one space between words, one empty line between blocks). Comments stay. A script with a fault is not touched. `--join` also makes one text of the lines that one person says in a row. In CI, `--verify` only says which files are not in form.
- **`--describe-quests <folder|file> [--texts] [--language pt|en] [--data <folder>]`**: the summary; `--texts` adds the persons with their numbers and everything the player reads.

  ```
  The First Hunt (first_hunt)
    Who:    captain (20355), from level 5, once
    hunt:   kill 10 wolf (102). Then back to captain
    Prize:  3000 experience, 1000 yang
  ```

- **`--play-quest <file>`** (built): plays a quest in the terminal with no client, server or database. It compiles as the server does and runs the same code against a player that only exists in memory: the server's own services, without a database, a shared cache or a queue of writes, a clock that only `wait` moves and dice that `roll` can lay down.

  ```
  > talk captain
    The old wolf of the mill took 3 sheep.
      0  Accept
      1  Not now
  > 0
  [step] plan
  [panel] Decide with the Captain
  > talk captain
    How do you want to catch it?
      0  By force.
      1  With bait.
  > 1
  [step] boars
  [saved] way = bait
  > kill boar 10
  > wait 11 minutes
  > relog
  ```

  `help` lists the commands; `back` takes the last one back. `--commands <file>` reads them from a file, where `expect <text>` makes a cheap test of a quest, and `--all-ways` walks every option and both ends of every draw from every state it reaches and prints the talks: what a proof-reader wants. It names the steps it never came to and ends with 1, but for those that a `skip` in the file of `--commands` names. It stops, and says so, at 500 states or 5,000 ways.
- **VS Code** (built): `tools/vscode-quests`, a grammar file for the colours, brackets and comments, plus a task that runs the check, so that faults are red lines and entries of the Problems list. No language server.
- **Reload without a restart** is possible, with rules, and comes last: `/questreload` (staff) reads and checks the folder off the tick; any fault and nothing changes. Then, between two ticks, it changes a quest **only if no online player is in it or talking**, and lists those it did not. A player who is offline reads the new version at his login, exactly as after a restart. What binds items for the whole server (a new `drop`) still needs a restart.

## 9. Examples

Three shorter ones, that run today, are in [writing-quests.md](../../guide/guides/writing-quests.md).

### 9.1 The Two Paths (`sino_03`), as it is today

The same lines, steps (`path`, `skill`, `hunt`), counters (`skill`, `wolves`) and reward as `sino_03.quest.json`. The converted file (`content/quests/sino_03.quest`) also has the keys of the texts, left out here.

```quest
// The Old Woman makes the player choose the path of his class, for ever.
// He then puts a point in a skill of it, hunts 15 wolves and comes back for the prize.
quest sino_03 "Os Dois Caminhos" | "The Two Paths"

npc woman = 9006
monster wolf = 102
item blue_potion = 27004

counter "Lobos" | "Wolves"
full "Arranja espaço no inventário e volta." | "Make room in your bag and come back."
busy "Estou ocupada. Volta a falar comigo." | "I am busy. Talk to me again."

text wait = "Pensa com calma. Eu não saio daqui." | "Think it over. I am not going anywhere."

text first_path = by class {
    warrior "Corpo" | "Body"
    ninja "Lâmina" | "Blade"
    sura "Arma Encantada" | "Enchanted Weapon"
    shaman "Dragão" | "Dragon"
}

text second_path = by class {
    warrior "Mente" | "Mind"
    ninja "Arco" | "Bow"
    sura "Magia Negra" | "Black Magic"
    shaman "Cura" | "Healing"
}

start {
    from woman
    level 5
    after sino_02
    offer {
        woman: "Então és tu que o Capitão anda a gabar." | "So you are the one the Captain praises."
        woman: "Os lobos não têm medo de músculos." | "The wolves do not fear muscles."
        woman: "Têm medo de quem sabe o que faz." | "They fear those who know what they do."
        woman: "Cada arte tem 2 caminhos. Escolhe um," | "Every art has 2 paths. Choose one,"
        woman: "e escolhe bem: não há volta atrás." | "and choose well: there is no way back."
    }
    on accept {
        go path and talk
    }
}

step path {
    goal talk woman "Escolher um caminho" | "Choose a path"

    on talk woman {
        if skill_path is not none {
            go skill and talk
        }
        woman: "Que caminho queres seguir?" | "Which path do you want to follow?"
        // our client chooses in its own window; the others in the talk
        open skill_path window otherwise {
            choose {
                option first_path {
                    confirm(a, first_path)
                }
                option second_path {
                    confirm(b, second_path)
                }
                option "Ainda não sei." | "I do not know yet." {
                    woman: wait
                }
            }
        }
    }

    on path chosen {
        advice()
        go skill
    }
}

piece confirm(way, name) {
    woman: "O caminho {name}. Tens a certeza?" | "The path of {name}. Are you sure?"
    choose {
        option "Tenho." | "I am." {
            set skill_path to way
            go skill and talk
        }
        option "Deixa-me pensar." | "Let me think." {
            woman: wait
        }
    }
}

piece advice() {
    if path_point {
        woman: "Já puseste um ponto numa habilidade: conta." | "You already put a point in a skill: it counts."
        woman: "Vai à caça de {monster:wolf|Lobos} e usa-a." | "Hunt {monster:wolf|Wolves} and use it."
    } else {
        woman: "Abre a {key:skills|janela das habilidades}" | "Open the {key:skills|skills window}"
        woman: "e põe um ponto na primeira que te agradar." | "and put a point in the first that pleases you."
        woman: "Depois vai à caça de {monster:wolf|Lobos} e usa-a." | "Then hunt {monster:wolf|Wolves} and use it."
    }
    woman: "Quero ver que aprendeste alguma coisa." | "I want to see that you learned something."
}

step skill {
    goal skill: raise skill "Pôr um ponto numa habilidade" | "Put a point in a skill"
    letter "Põe um ponto numa habilidade." | "Put a point in a skill."

    on talk woman {
        if skill_path is none {
            go path and talk
        }
        advice()
    }

    on done {
        go hunt
    }
}

step hunt {
    goal wolves: kill 15 wolf "Lobos" | "Wolves"
    back to woman "Voltar à Idosa" | "Go back to the Old Woman"
    letter "Abate Lobos e volta à Idosa." | "Slay Wolves and go back to the Old Woman."

    on talk woman {
        if not done {
            woman: "Ainda faltam *{left:wolves}* {monster:wolf|Lobos}." | "*{left:wolves}* {monster:wolf|Wolves} still remain."
            stop
        }
        finish {
            experience 3000
            yang 3000
            item 5 blue_potion
        }
        woman: "Vi-te da janela. Ainda bates como um" | "I watched from the window. You still hit like a"
        woman: "carroceiro, mas já não bates às cegas." | "carter, but no longer blindly."
        woman: "O Ferreiro quer falar contigo." | "The Blacksmith wants to talk to you."
        woman: "Coisa do sino, diz ele." | "About the bell, he says."
    }
}
```

### 9.2 The Biologist, the step of level 30

To show chances, a wait, an item that is taken and a lasting bonus. The rules are those of [biologist.md](biologist.md): 60 % accepted, 90 % with the elixir, 24 hours between two pieces. The numbers of items, monsters
and prizes are invented. The whole Biologist, with two levels, is [a page of its own](../../guide/guides/biologist.md).

```quest
// The Biologist wants 3 pieces, one every 24 hours. Some spoil; an elixir makes that rarer.
// After the third he wants a stone, and pays with a box and 100 life for ever.
quest bio_30 "O Biólogo: nível 30" | "The Biologist: level 30"

npc biologist = 20084
monster carrier = 101
item piece = 30001
item stone = 30002
item box = 30003
item elixir = 50910

saved ready_at time
saved helped yes or no

text too_early = "É cedo. Volta daqui a {left:ready_at}." | "Too early. Come back in {left:ready_at}."

start {
    from biologist
    level 30 otherwise "Volta quando tiveres nível 30." | "Come back when you are level 30."
    offer {
        biologist: "Estudo os monstros desta terra." | "I study the monsters of this land."
        biologist: "Preciso de 3 {item:piece}." | "I need 3 {item:piece}."
        biologist: "Traz uma de cada vez: algumas estragam-se." | "Bring 1 at a time: some of them spoil."
    }
}

step pieces {
    goal got: count 3 "Levar {item:piece}" | "Bring {item:piece}"
    drop piece from carrier 5% up to 3

    on talk biologist {
        biologist: "Já aceitei {got} de 3." | "I have accepted {got} of 3."
        if now < ready_at {
            biologist: too_early
        } else {
            biologist: "Podes dar-me a próxima." | "You can give me the next one."
        }
    }

    on hand piece to biologist {
        if now < ready_at {
            biologist: too_early
            stop
        }
        let accepted = chance 60%, or 90% if helped
        together {
            take 1 piece
            set helped to no
            set ready_at to now + 24 hours
            if accepted {
                add 1 to got
            }
        }
        if done {
            biologist: "Era a última. Bom trabalho!" | "That was the last one. Good work!"
        } else if accepted {
            biologist: "Esta serve. Volta daqui a 24 horas." | "This one is good. Come back in 24 hours."
        } else {
            biologist: "Estragou-se. Volta daqui a 24 horas." | "It is spoiled. Come back in 24 hours."
        }
    }

    on hand elixir to biologist {
        if now < ready_at {
            biologist: too_early
            stop
        }
        if helped {
            biologist: "Já tomei um. Dá-me a peça." | "I already had one. Give me the piece."
            stop
        }
        together {
            take 1 elixir
            set helped to yes
        }
        biologist: "Agora vejo melhor. Dá-me a peça." | "Now I see better. Give me the piece."
    }

    on done {
        go keystone
    }
}

step keystone {
    goal stone_in: hand 1 stone to biologist "Levar {item:stone}" | "Bring {item:stone}"
    drop stone from carrier 1% up to 1

    on talk biologist {
        biologist: "Falta só uma {item:stone}." | "Only a {item:stone} is missing."
        biologist: "Os mesmos monstros guardam-na." | "The same monsters keep it."
    }

    on hand stone to biologist {
        finish last_stone {
            take 1 stone
            item 1 box
            bonus life 100
        }
        biologist: "A minha pesquisa está completa." | "My research is complete."
        biologist: "Ficas com mais 100 de vida, para sempre." | "You keep 100 more life, for ever."
    }
}
```

### 9.3 The Wolf at the Mill, a new one

Two ways to do it, a time limit that sends the player back to the choice, and a boss of its own that the bait makes weaker. It stays an example: it is not shipped.

```quest
// An old wolf steals sheep at the mill. The player goes at once, or slays 10 boars for bait first.
// He has 10 minutes to slay it. If it gets away he chooses again. The bait makes it weaker.
quest mill_wolf "O Lobo do Moinho" | "The Wolf at the Mill"

npc captain = 20355
monster boar = 109
boss old_grey = 107
item potion = 27002
place mill = "old_mill"

saved way one of force = 1, bait = 2
saved failed number 0 to 99

start {
    from captain
    level 18
    after sino_07
    offer {
        captain: "O velho lobo do moinho levou 3 ovelhas." | "The old wolf of the mill took 3 sheep."
        captain: "Os meus homens já não querem lá ir." | "My men no longer want to go there."
        captain: "Tu tocaste o sino. Não tens medo dele." | "You rang the bell. You do not fear it."
    }
    on accept {
        go plan and talk
    }
}

step plan {
    goal talk captain "Decidir com o Capitão" | "Decide with the Captain"

    on talk captain {
        if failed > 0 {
            captain: "Fugiu-te. Acontece aos melhores." | "It got away. It happens to the best."
        }
        captain: "Como o queres apanhar?" | "How do you want to catch it?"
        choose {
            option "À força." | "By force." {
                set way to force
                captain: "Então vai já. Tens 10 minutos" | "Then go now. You have 10 minutes"
                captain: "antes que ele volte para a floresta." | "before it goes back to the forest."
                go hunt
            }
            option "Com isco." | "With bait." {
                set way to bait
                captain: "Esperto. Abate 10 javalis primeiro:" | "Clever. Slay 10 boars first:"
                captain: "de barriga cheia, ele luta pior." | "on a full belly, it fights worse."
                go boars
            }
            option "Ainda não sei." | "I do not know yet." {
                captain: "Decide-te antes que faltem mais ovelhas." | "Decide before more sheep are gone."
            }
        }
    }
}

step boars {
    goal bait_meat: kill 10 boar "Javalis para o isco" | "Boars for the bait"
    back to captain "Voltar ao Capitão" | "Return to the Captain"

    on talk captain {
        if not done {
            captain: "Faltam {left:bait_meat} javalis." | "{left:bait_meat} boars to go."
            stop
        }
        captain: "Chega e sobra. O isco já lá está." | "More than enough. The bait is in place."
        captain: "Tens 10 minutos. Vai ao moinho!" | "You have 10 minutes. Go to the mill!"
        go hunt
    }
}

step hunt {
    goal wolf: kill 1 old_grey "O velho lobo do moinho" | "The old wolf of the mill"
    letter "Vai ao moinho e abate o velho lobo." | "Go to the mill and slay the old wolf."

    limit 10 minutes "Tempo" | "Time" {
        add 1 to failed
        tell "O lobo fugiu. Volta ao Capitão." | "The wolf got away. Go back to the Captain."
        go plan
    }

    on talk captain {
        captain: "Que fazes aqui? O moinho é para lá!" | "What are you doing here? To the mill!"
    }

    on arrive mill {
        if way is bait {
            spawn old_grey at mill for 10 minutes with 60% life
            tell "O lobo larga o isco e vira-se para ti." | "The wolf drops the bait and turns to you."
        } else {
            spawn old_grey at mill for 10 minutes
            tell "O velho lobo salta de trás do moinho!" | "The old wolf leaps from behind the mill!"
        }
    }

    on lost old_grey {
        tell "Perdeste-lhe o rasto. Volta ao moinho." | "You lost its trail. Go back to the mill."
    }

    on done {
        go report
    }
}

step report {
    goal talk captain "Contar ao Capitão" | "Tell the Captain"

    on talk captain {
        if way is force {
            finish {
                experience 80000
                yang 30000
                item 20 potion
            }
            captain: "De frente, e sem isco. Como antigamente." | "Head on, with no bait. Like the old days."
        } else {
            finish {
                experience 80000
                yang 20000
                item 20 potion
            }
            captain: "Cabeça primeiro, espada depois. Gosto." | "Head first, sword later. I like it."
        }
        if failed is 0 {
            captain: "E à primeira! Hoje pago eu o jantar." | "And at the first try! Dinner is on me."
        }
    }
}
```

## 10. Building it

What [writing-quests.md](../../guide/guides/writing-quests.md) lists is what the server has today. Any other word of this page is refused with "is a word of the language that this server does not have yet".

Each piece is one PR to `main` with its tests; sizes as in the backlog (S, M, L). Each goes to the `code-reviewer`, and the ones marked * to the `security-engineer` as well.

| PR | What | Size | Done when |
|---|---|---|---|
| 1* | **The language for talks and hunts**: parser, faults, compile, run. `start`, `offer`, `step`, `goal kill`, `goal talk`, `goal raise skill`, `back`, `letter`, `on talk`, `on done`, `on path chosen`, speech and `tell`, `choose`, `if`, `saved`, `text`, `by class`, `piece`, the skill path, `go`, `stop`, `page`, `pay`, `finish`, the re-check after an answer, the counted budget, `--check-quests` with `--text`, `--format-quests`, `--describe-quests`; `writing-quests.md` with its test. **Usable alone** | L | A bot plays a new quest to the prize, with a relog in the middle; a stop between the prize and its save pays once; `sino_03` as a script passes its E2E tests with the assertions unchanged; a table of wrong scripts gives the exact messages; random input neither throws nor hangs; a kill that nobody asked for allocates 0 bytes |
| 2 | `--play-quest`, the colours and the check task of VS Code (**built**); the names of the realm printed by `--check-quests --data` | M | The dry run and the server give the same talk for the same answers, in a test |
| 3* | `bring`, `drop`, `take`, `hand`, `together`, `buy`, `wear`, `duel`, `party`, `by` for items, `item ... for`, `server`, `notice`, `daily`, `use` of shared pieces; the benchmark of a kill that counts | L | A test for each word; no more than 5 % against `main` |
| 4 | The other seven quests move, one commit each | M | All E2E tests of the chain, the run of quests 1 to 7 in a row, and the tests of saved states |
| 5 | `chance`, `pick`, `time`, `wait`, `limit`, `use item`, `level`, `login`, places and `arrive`, the start without a person | M | E2E: a limit that ends while the player is away; `free_retry` found |
| 6* | `boss` and `spawn`, `move`, `bonus` | M | E2E of the two examples 9.2 and 9.3; a stranger cannot hurt the boss; a restart in the middle; no boss is left behind after 1,000 calls |
| 7 | JSON is removed, with its pages (**built**) | S | Nothing reads `.quest.json`, and the start says so when it finds one; ADR-010 says what replaced it |
| 8* | `/questreload` | M | A quest with a player in it is refused; faults change nothing; offline players go on |
| 9* | `finish`/`pay` that also take yang (`cost`), `read` (the closed list of the realm's files that a script may take numbers from), `input`, `was ... when`. The horse's first test and the Soul Stone move | M | Their E2E tests, unchanged |
| 10* | `ride` and `hunt` goals in the saddle, `on dismount`, `on placed`, `on logout`. The horse's training moves | L | Its E2E tests, unchanged |
| 11* | The Biologist moves; `BiologistQuest`, `BiologistFile` and `biologist.json` go | L | Its E2E tests, unchanged; every state a player can be saved in plays on, bonuses included |
| 12* | **Built** (3.10): `period`, `during`, `each time`, `drop ... during`, `is on` | M | The tests that 3.10 names |
| 13* | (3.11) `on use` as a start, `alone` for who did most of the damage, `hunts`, `pick`, `or` between amounts, giving up: **built** | M | The tests that 3.11 names |

## 11. Every quest moves

The owner's decision: every quest is a script. **A quest never exists twice**: the commit that adds `<id>.quest` deletes the JSON file or the C# class, and the server refuses to start with one id in both. For each: the id, the
saved state names and the flags stay, or the script says `was`; a test loads every state the old version could save and plays on; the E2E tests keep their assertions.

### 11.1 The quests

| Quest | Today | Words it needs beyond PR 1 | PR | State |
|---|---|---|---|---|
| `sino_03` The Two Paths | a script | none | 1 | moved |
| `sino_01` | a script | `map` | 4 | moved |
| `sino_02` | a script | `buy`, `wear`, `has` | 4 | moved |
| `sino_04` | script | `bring`, `drop`, `item ... for` by class and path | 1 | moved |
| `sino_05`, `sino_06` | a script | `kill ... with party of`, `finish duel` | 4 | moved |
| `sino_07` | a script | `server`, `notice` | 4 | moved |
| `sino_d1` | a script | `daily`, a goal whose monsters `by level` chooses, `experience 5% of missing` | 4 | moved |
| New quests of the levels 17 to 30 | not merged | those above | their own | written as scripts |
| `horse`: the first horse's test | a script | `limit`, `time`, `kill ... alone`, `take ... into` and `give back`, `horse level 1`, `on counted` | 9 | moved |
| `horse_training`: levels 2 to 21 | a script; the rides and hunts are the realm's own | `repeats`, `arrive ... mounted`, `kill ... alone mounted`, a place for each kingdom, `chance`, `limit`, `time`, `on dismount or placed or logout`, `horse level next`, `was ... when` | 10 | moved |
| `soul_stone`: the Soul Stone (grand master) | a script, no saved state | `on use item`, `choose skill`, `input`, `train skill` as one action of the engine (its cost, chance and wait stay in C#) | 9 | moved |
| `biologist` | a script of the realm, from the page of the guide; none is shipped | `hand`, `take`, `drop`, `chance`, `time`, `note`, `bonus`, `was ... when`, `was paid when` | 11 | moved |

The words of each quest are read again in its own PR; this table is the plan, not the proof. No second quest about the skill path exists in the code: the choice itself is `sino_03`, and the window that offers it is the engine's.

**The Biologist.** One script with three steps for each level after the first (`before_40`, `level_40`, `level_40_stone`), made of the same shared pieces. No game table is in this
repository, so none is shipped: the page [The Biologist](../../guide/guides/biologist.md) holds the whole script with invented numbers, and the tests play it. A player saved as `open` with `step` 3 and `part` 1 goes on by
`step level_50_stone was open when step is 3 and part is 1`. The lasting bonuses he had were worked out from those two numbers and his choices: `pay stone_30 was paid when step > 1` and `finish life_40 was paid when c2 is 1` set the marks when he next comes in,
before anything reads them. The start stops while `biologist.json` is there and the realm has no such script. There is no command that converts the file: the page says where each field went.

### 11.2 Services: they stay, listed

| Class | What it is | Could the language take its talk? |
|---|---|---|
| `StorageQuest` | Opens the storage | Yes, one line and `open storage window`. No gain: it says nothing |
| `SashQuest` | Asks which sash window, opens it | Yes: a `choose` and `open sash window` |
| `TeleporterQuest` | Menu of destinations from the realm's files | No: the menu is a list that is made while it runs |
| `GuildManagerQuest` | Founds and disbands a guild | The talk yes; the founding would be one action of the engine |
| `MarriageQuest` | Engagement, wedding, divorce | No: two players answer, and both are written together |
| `DungeonQuest` | The dungeon's prizes of one player, no talk | No: the dungeon runs it |
| `RidingSkillsQuest` | Two numbers of the riding skills, no talk and no task | No: it is storage, not a quest |
| `HorseStableQuest`, the ticket, the revival and the horse's name | Services inside the class of the horse's first test | They keep the class, under the id `stable`; the test left it |
| `InternalQuest` | The menu of a person with several quests | No: it is the engine's |
