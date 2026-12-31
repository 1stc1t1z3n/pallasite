# Writing a quest

You do not have to be a programmer to write a quest. A quest is one text file that reads almost like the plan of it: who gives it, what there is to do, what each person says and what he pays. This page explains one small quest line by line, then has every word in one table, and then three larger quests to copy from.

## Your first quest

```quest
// The Captain asks for 10 wolves and pays for them.
quest first_hunt "A Primeira Caçada" | "The First Hunt"

npc captain = 20355
monster wolf = 102

counter "Lobos" | "Wolves"

start {
    from captain
    level 5
    offer {
        captain: "Os lobos chegam cada vez mais perto da aldeia. Abate {count:wolves} e volta a falar comigo." |
            "The wolves come closer to the village every day. Slay {count:wolves} and talk to me again."
    }
}

step hunt {
    goal wolves: kill 10 wolf "Lobos" | "Wolves"
    back to captain "Voltar ao Capitão" | "Return to the Captain"
    letter "Abate os lobos perto da aldeia." | "Slay the wolves near the village."

    on talk captain {
        if not done {
            captain: "Ainda faltam {left:wolves}." | "There are {left:wolves} left."
            stop
        }
        finish {
            experience 3000
            yang 1000
        }
        captain: "Bom trabalho. Dorme descansado." | "Good work. Sleep well."
    }
}
```

This is a whole quest and it runs as it is. From the top:

| Line | What it means |
|---|---|
| `// The Captain asks...` | A note for people. The server does not read what stands after `//` |
| `quest first_hunt "A Primeira Caçada" \| "The First Hunt"` | The quest begins. `first_hunt` is its short name, in small letters and with no spaces, and the file must have the same name: `first_hunt.quest`. Then the title. **Every text is written twice, Portuguese, then `\|`, then English**, and each player reads his own language |
| `npc captain = 20355` | The game knows people by numbers. Here you give number 20355 the name `captain`, and below you only write `captain` |
| `monster wolf = 102` | The same for a monster. For an item the word is `item` |
| `counter "Lobos" \| "Wolves"` | The word beside the count in the player's quest page |
| `start {` | Here begins the part about who gets the quest. `{` opens a part and `}` closes it, and what stands between them belongs to it |
| `from captain` | The Captain gives it |
| `level 5` | From level 5 |
| `offer {` | What is said before the player answers yes or no. The server shows the two answers by itself |
| `captain: "Os lobos..." \|` | The Captain says this. The line is long, so it goes on in the next one after the `\|`. `{count:wolves}` becomes the number of wolves he asks for, here 10: change it below and the text is still right |
| `step hunt {` | What there is to do after a yes. A quest has one step or many |
| `goal wolves: kill 10 wolf "Lobos" \| "Wolves"` | Slay 10 wolves. `wolves` is the name of this count, and the text is the line that the player sees |
| `back to captain "..." \| "..."` | When the wolves are done, the page says to go back to the Captain |
| `letter "..." \| "..."` | What the player reads when he clicks on the quest |
| `on talk captain {` | What happens when he talks to the Captain during this step |
| `if not done {` | Only when there are still wolves to slay |
| `captain: "Ainda faltam {left:wolves}." \| "..."` | `{left:wolves}` becomes the number still to slay |
| `stop` | The talk ends here. Without it the Captain would go on and pay |
| `finish {` | The wolves are done: pay what stands inside, and the quest is over |
| `experience 3000` and `yang 1000` | The prize |
| `captain: "Bom trabalho..." \| "..."` | What he says once he has paid. If he could not pay, nobody hears it |

### Try it

1. Copy it into a new text file `data/quests/first_hunt.quest` of your server. Any editor will do; save it as UTF-8, so that `ç` and `ã` stay right.
2. Check it. Open a terminal in the folder of the server (on Windows: open the folder, type `cmd` in the address bar and press Enter) and type:

   ```
   .\Pallasite.Single.exe --check-quests data/quests --text --data data
   ```

   `Pallasite.Single` is the program that starts your server. On Linux write `./Pallasite.Single`, and where the game server is a program of its own, `Pallasite.Game`. This starts nothing: it reads the files and answers. `--text` gives the answer in lines for a person, and `--data data` also looks at the game's own files, to say if a number is nobody's. The answer is empty when all is well. If not, it says the line, the column and what to do.

3. Start the server again: quests are read at the start. A quest with a fault stops it, and it says all the faults at once. A warning is said and stops nothing. At most 100 errors and 100 warnings are listed.
4. Talk to the Captain with a character of level 5 or more.

Now change something small, such as the number of wolves or the prize, and check it again. Then look for what you need in the table of words.

### Where the numbers are

The numbers are the ones of your own game data. For the people of the villages, look at the top of the quests that come with the server, in `data/quests/shipped`. For the rest use a list of your client or, with the source of the server at hand, the [export for a wiki](wiki-export.md), which writes every item and monster with its number and name.

When you are not sure of a number, write it and let the server tell you whose it is:

```
.\Pallasite.Single.exe --describe-quests data/quests/first_hunt.quest --texts --language pt --data data
```

With `--data` it prints the name of the game next to each number, such as `captain = 20355 (...)`. If it is somebody else, try another number.

### Colours and red lines in the editor

With Visual Studio Code, the folder `tools/vscode-quests` of the source gives colours to the scripts and a key, `Ctrl+Shift+B`, that runs the check of step 2 and marks each fault in its line. Its `README.md` says how to put it in.

### Play it without a server

This plays the quest in the terminal. There is no server, no client and no database: the player exists only there, and it is the same code of the server that answers him, so what he reads is what a player reads in the game.

```
.\Pallasite.Single.exe --play-quest data/quests/first_hunt.quest --level 5 --class ninja --language pt
```

Then type what the player does, and read what changes: his step, what is saved of him, his panel, his bag.

```
> talk captain
> 0
[step] hunt
> kill wolf 10
> relog
> talk captain
```

`0` is the first answer of the question. `help` lists the rest: `hand claw to smith`, `arrive mill`, `wear`, `buy`, `use`, `duel`, `ride`, `wait 2 hours`, `period feast over` and `period feast on`, `roll 10` (what the dice give next), `bag full` or `bag full 2` (two places stay free), `leave` (he walks away with the window open), `state`, and `back`, which takes the last command back.

- **A quest with a test.** Write the commands in a file, one on each line, with `expect` and the words that must have been shown, and give it with `--commands try.txt`. It ends with a fault at the first command that cannot be done and at the first words that are not there.
- **Everything at once.** `--all-ways` tries every answer, both ends of every draw and every step, with things in the bag and without, and prints all the talks and what each payment gives and takes; what gives an item is tried with a full bag too. The same talk with other numbers is one line: `1..20 to go`. It is the quickest way to proofread a quest. At the end it names the steps that the player never came to, and that is a fault (exit code 1): give him what he needs, or write `skip` and the names of the steps that are for somebody else. When the quest is only for a player who has something first, say it in the file of `--commands`: `level 40` and `horse 10`, or `path a`; `ride` puts him in the saddle for a ride.
- Without `--data` every number exists, and is called what your script calls it. With `--data data` the items, the monsters and the experience are your realm's.
- `goals` does all that the step asks for. Use it for what one player alone cannot do, such as a hunt with a party.

It does not know the maps of the realm or who stands where, and the wait between two trainings with a Soul Stone goes by the clock of the computer, so `wait` does not shorten it.

### Three more helpers

The same line is good for reading a quest aloud. `--texts` (with an s, not the `--text` of the check) prints all its talks, letters and answers in one language. What changes while it is played stands between `<` and `>`. Without `--texts` you get a few lines for each quest: who gives it, what it asks and what it pays.

```
.\Pallasite.Single.exe --format-quests data/quests --verify
.\Pallasite.Single.exe --format-quests data/quests
```

The first only says which files have their spaces and empty lines out of order. The second puts them in order: **it writes over your files**, so keep a copy if you want the old form. The words stay the same, and a file with a fault is not touched.

## The rules

- One thing on each line. Blocks go between `{` and `}`. A line that is too long goes on after its `|`.
- Words and names are in small letters: `old_captain`. After `//` comes a note that the server does not read. Begin the file with one that says what the quest does.
- Every text is written twice, Portuguese then English: `"Olá." | "Hello."`. An option has room for 30 letters, a line of the panel 32, a title 28, a letter 200.
- **What somebody says is one text, as long as he talks** (600 letters at most). The server breaks it into lines and pages. Write who speaks once and the whole text after it, one line of the file for each language: an editor can show long lines wrapped (`Alt+Z` in VS Code). `{p}` begins a new line, for a list. The old way, one line of the file for each line of the talk, still works, and `--format-quests data/quests --join` makes one text of the lines that one person says in a row.
- Numbers of people, monsters and items stand only at the top of the file, each with a name. Below it, use the names.

## All the words

The first column says where a word may stand. `...` is where your own text goes.

| Where | Write | What it does |
|---|---|---|
| Top | `quest wolf_hunt "..." \| "..."` | The id, which is the name of the file, and the title |
| | `npc captain = 20355`, `npc guardian = 11000, 11002, 11004` (another one in each kingdom), `monster wolf = 102, 103`, `item potion = 27001` | Names for numbers |
| | `monster prey = by level { to 12: 105, 109` ... `above: 107 }`, one line for each | Other monsters for each level, for a `kill` goal. The levels rise and `above` is the last. His level chooses when the quest begins, and it stays so to the end of the round. `{monster:prey}` in a text says which: the names of the game, or your own words at the end of each line: `to 12: 105, 109 "Lobos ou Javalis" \| "Wolves or Boars"`. One in a quest |
| | `place mill = "old_mill"` | A place of the realm. Where it is stands in the options of the server and not here: `Game:Quests:Places:old_mill` with `Map`, `X`, `Y` and `Radius`. `place gate = "gate_{kingdom}"` is another place for each kingdom, `gate_shinsoo`, `gate_chunjo` and `gate_jinno` in the options; who has no kingdom has no such place |
| | `period feast = "halloween"` | A period of the server's options, `Game:Periods:Dates:halloween`, which has the dates: the script has none. See [A quest of a season](#a-quest-of-a-season) |
| | `server bells = "bell_{kingdom}"` | A number of the whole server, or of each kingdom. A prize adds to it; a quest cannot ask for it yet. When two quests add to the same one, both end the line with `shared` |
| | `item weapon = by class { warrior 20 ... }` | Another item for each class. All 4 must be there; a `lycan` line may be added, else he has the warrior's. `ninja 1003, path b 2003`: another one for who is on that path |
| | `text wait = "..." \| "..."` | A text to use more than once. `text art = by class { warrior "..." \| "..." ... }`: one for each class. `text village = by kingdom { shinsoo "..." \| "..." ... else "..." \| "..." }`: one for each kingdom, and `else` for who has none |
| | `saved tries number 0 to 9`, `saved warned yes or no`, `saved way one of force = 1, bait = 2`, `saved ready_at time`, `saved paid yang` | What the quest remembers of the player: a number, a yes or no, one of some words, a moment, or yang that was taken from him. Do not change the numbers later |
| | `counter`, `full`, `busy` and a text | The name of the count in the quest page; what he reads with a full bag, and when he walked away. **Leave `full` and `busy` out** when the server's own lines will do ("Não tens espaço para o que te quero dar.", "Acaba o que estás a fazer e fala comigo de novo."): a realm changes those once for all its quests, in the file `realm.json` that stands below this table |
| | `piece greet(name) { ... }` | Lines to use in several places: `greet(wait)`. What is given to it may be a text, `greet("..." \| "...")`, as long as fits where the piece shows it |
| `start` | `from captain`, `level 5`, `level 5 to 20`, `level 5 otherwise "..." \| "..."` | Who gives it, from which level, and what he says below it |
| | `by itself` | Nobody gives it, in the place of `from`. It is a line of his quest page from its level on, and a click on that is the offer: see [A hunt for each level](#a-hunt-for-each-level). Such a quest is done once |
| | `on use letter`, `on use easy, normal` | Using the item begins it, in the place of `from`, and one of the item is used up. See [A quest that begins with an item](#a-quest-that-begins-with-an-item). An `on use` with a block, outside `start`, is another thing: a whole quest without steps |
| | `class ninja, sura`, `kingdom jinno`, `after first_hunt`, `if ...` | Who else may not have it |
| | `daily "Volta amanhã." \| "Come back tomorrow."` | He can do it again after the daily reset. The text is what he reads until then. Each round begins at 0 and a `pay` on the way is paid again. What `saved` holds stays from one day to the next. If he should choose anew every day, clear it when he accepts: `set way to none` in `on accept` |
| | `during feast` | He gives it only while the period is on. `during feast otherwise "..." \| "..."` is what he says outside it. Who has begun may go on after the end; with `during feast and 3 days after` he may do so for three more days (or `hours`), and is then as if he had not begun: what he gathered stays in his bag |
| | `each time`, `each time "..." \| "..."` | With `during`: once in each period, so again next year. The text is what he reads until then. Payments on the way open with it, and a round has the limits of a `daily` quest. `daily` with `during` is another quest each day of the feast |
| | What a prize is worth | A shop turns a prize into yang, so the check counts what a shop pays for the items. `daily`: all the yang of a round, in every `pay` on the way and in its `finish`, with what a shop pays for its items, is at most `Game:Quests:Limits:MaxYangDaily`; what the quest takes is not taken off. `repeats`: what a shop pays for the items of a `finish` is at most what that `finish` takes, the yang and what a shop pays for the items it takes. An item that no shop buys counts as nothing, given or taken; so does one that this quest drops without `tradeable`. Players may still sell it to each other: that moves yang from one to the other and makes none. A horse and a number of the server are not counted, nor what is inside a box that is given |
| | `repeats` | He can do it again as soon as it ends, so the quest is never done. It gives neither yang nor experience, and an item, a horse or a number of the server only when the same `finish` takes something from him; there is no `pay`. What `saved` holds stays. He sees no arrow to the person who gives it |
| | `offer { }`, `accept`, `refuse`, `refused` | What is said before he accepts; other words for the two answers and for the reply to a no. `stop` in an offer ends the talk with no question: `if now < ready_at { captain: "..." \| "..." stop }`, each on its line |
| | `on accept { go hunt }` | Only when the quest does not begin in its first step. `go start` here leaves him as he was |
| `hunt 7: kill 10 boar or 5 wolf { }` | `experience`, `yang`, `item`, `horse level`, `add` to a number of the server, `notice` | In the place of steps: a hunt for one level, with its prize. See [A hunt for each level](#a-hunt-for-each-level) |
| `hunts easy alone { }` | `kill 35 wolf`, `kill 25 wolf and 5 bear`, `finish { }`, `pick 2, or all 10% { }` | In the place of steps: the hunts that an item gives, one of them drawn. See [An item that gives one of several hunts](#an-item-that-gives-one-of-several-hunts) |
| `step hunt { }` | `goal wolves: kill 15 wolf "..." \| "..."` | A hunt. The text is the line of the panel |
| | `goal stone: kill 1 metin with party of 2 "..." \| "..."` | Counts only when at least two of his party, himself too, were alive and near it when it fell, and had taken part in a fight a short time before. Each of them counts it in his own quest, and so does every other party that hit it enough |
| | `goal wolves: kill 15 wolf alone "..." \| "..."` | Only the ones on which he did most of the damage count, whoever struck last, and not those of his party. See below, "Who a kill counts for" |
| | `goal seen: arrive mill, bridge "..." \| "..."` | Go there, in any order, or one after the other with `in order` at the end. 15 places at most in a step. Each has an arrow on the map; in order, only the next one has. His own steps must take him in |
| | `goal way: arrive mill mounted "..." \| "..."`, `goal dogs: kill 5 dog mounted "..." \| "..."` | Counts only in the saddle, on his own horse or a hired one. `mounted` is the last word before the text |
| | `goal claws: bring 5 claw to smith "..." \| "..."` | The player drags them onto the person, or talks to him with them in the bag, all at once or not. The person asks, and takes them only on a yes. What is needed is taken, then the person says his `on talk` |
| | `goal claws: hand 5 claw to smith "..." \| "..."` | The same line in the panel, but the script says what happens: `on hand claw to smith` takes the thing and raises the count with `add 1 to claws`. For what may be refused, spoiled or made to wait |
| | `drop claw from wolf, dog 20% up to 5` | The item falls for this player only, in this step, while he has fewer than 5. Above 25% the step must have a `bring` or `hand` goal for the item. Use an item that only quests use: it is bound to its owner, and one that the realm also drops, sells or crafts with is refused |
| | `drop stone from wolf 1% up to 1 tradeable` | The same, but not bound: he may give it to somebody, sell it, store it or let it lie, as far as the realm's items table lets him. It still falls only for who is in the step, and `up to 1` is what he has in his bag at that moment: whoever sells it finds another, so the chance is all that holds it back. Every drop of one item, in all the scripts, has the word or none has it; what players carry already follows the word when it is added or taken away. The check warns when a shop pays for the item, or when the Alchemist takes it apart (an old weapon or piece of armour of a level in his file), and refuses it in a quest that is `daily` or `repeats`: that would be yang, or fragments, without an end |
| | `drop wax from wolf 20% up to 5 during feast` | The same as the first, only while the period is on. It cannot be `tradeable`: what everybody may find at a feast is a drop of the period, in the options |
| | `goal potion: buy 1 potion "..." \| "..."` | Bought in any shop, from now on. Each purchase counts, also of one he sold before |
| | `goal worn: wear helmet "..." \| "..."` | Put on. The goal is met at once when he wears it already, also in a quest that can be done again |
| | `goal duel: finish duel level 10 other account "..." \| "..."` | A duel fought until one dies, won or lost. The other player must have level 10 or more and be of another account; both may be left out. A quest that can be done again should pay little for a duel or for a hunt with a party |
| | `goal talk captain "..." \| "..."` | Go and talk to somebody |
| | `goal point: raise skill "..." \| "..."` | Put a point in a skill of his path |
| | `goal signs: count 3 "..." \| "..."` | Counted by the script: `add 1 to signs` |
| | `back to captain "..." \| "..."` | Where to go once the goals are done |
| | `limit until: 30 minutes { ... go late }` | The step lasts so long, also in `hours` and `days`, and the time goes on while the player is away. When it ends and a goal is not reached, the block happens: it must end in a `go` or a `finish`. Goals reached in time stay reached. `until` is a name of yours: `{left:until}` in a talk says how long there is |
| | `letter "..." \| "..."` | What a click on the quest page says |
| | `note "Volta daqui a {left:ready_at}" \| "Back in {left:ready_at}" if now < ready_at` | A line of the panel that is there only while something is so. It names at most one thing that changes. A time is told there in whole hours, rounded up, until the last hour |
| | `on talk captain { }`, `on done { }`, `on path chosen { }` | What happens then |
| | `on hand claw to smith { }` | He dragged a claw onto the smith. Nothing is asked and nothing is taken but what the event takes: `together { take 1 claw add 1 to claws }`, each on its line. The step also has an `on talk smith`, for who comes with empty hands |
| | `on dismount { }`, `on placed { }`, `on logout { }` | He got off his horse, whatever the way; the server put him somewhere else, a map change included; he left the game. A map change is neither getting off nor leaving. One block may be for several: `on dismount or placed or logout { }`. They hold `tell`, `set`, `add`, `if`, `stop` and `go`, and `on logout` must end in a `go`: when the server stopped with him in the step, it happens at his next login |
| | `on counted wolves { }` | At each kill that counts for that hunt, or each place reached of an `arrive` goal. It only says things in the chat, with `tell` and `if`: `if done { tell "..." \| "..." } else { tell "{wolves}..." \| "..." }` |
| | `on use stone { }` | What an item does when it is used, in the place of its own use: a whole quest with no person, no `start`, no steps and no `saved`. Inside stand `tell`, `page`, `choose`, `again`, `if`, `stop`, `input`, `choose skill` and `train skill`. Closing the window ends it, and it ends too when the item leaves his bag in the meantime. One quest only may have it for an item, and the item cannot be one that is put on. An item that has a use already, a potion or a skill book, loses it: the check and the start warn |
| `steps hunt, road { }` | `on talk captain { }`, `on done { }` | Events that are the same in several steps, written once. Only `on` blocks. A step that has one of its own for the same thing is refused: take it out of one of the two places |
| In an event | `captain: "..." \| "..."` | He says it. Six lines are a page and the next one follows by itself; `page` begins one earlier |
| | `tell "..." \| "..."` | A text that nobody says |
| | `choose { option "..." \| "..." { } }` | Two to five answers. `option ... if tries < 3 {` hides one. The last is what closing the window answers, so it changes nothing |
| | `input "train" otherwise { }` | A box to write in, for a yes that nobody gives by accident. Spaces and capitals do not count. Another word ends the event, after the `otherwise { }` when there is one. Say the word in the text before it |
| | `choose skill "..." \| "..." otherwise { }` | Only in an `on use`: he is asked which of his skills at grand master he means, with a way out as the last answer. The `otherwise { }` is for who has none, and the event ends |
| | `train skill otherwise { }` | Trains the skill he chose, with one of the item he used, whether it works or not. **The server does it, not the script**: what it costs in alignment, the chance and the wait of 8 to 12 hours are its own, and it asks everything again first. When he cannot any more nothing is taken, and he reads the `otherwise { }` or `busy`. After it, `if trained` says how it went |
| | `again` | In an option: asks the same question again |
| | `if way is bait { } else if tries >= 2 { } else { }` | With `and`, `or`, `not`, `is`, `is not`, `<`, `<=`, `>`, `>=` |
| | `set way to bait`, `add 1 to tries` | Changes what is remembered |
| | `set ready_at to now + 22 hours` | Keeps a moment. Also with `minutes` and `days`, 60 days at most, `set ready_at to now` for this one, and `set ready_at to none` to forget it: then it has come. The clock is the server's and goes on while the player is away. `now + 12 to 24 hours` draws a whole number of hours each time |
| | `go hunt`, `go hunt and talk`, `stop` | Enters a step; enters it and goes on talking; ends the event |
| | `go start` | He gives up, or failed: the quest is as if he had not begun and is offered again. What `saved` holds and what was paid stay |
| | `finish { }` | Pays and ends the quest: `experience 3000` or `experience 5% of missing` (1 to 50, of what his level still needs) or `experience 5% of level 20` (1 to 50, of all that level 20 needs), `yang 3000`, `yang 2000 to 4000` (drawn at each try to pay, a full bag before it included; also for each kind of `experience`; the checks look at the bigger number), `item 5 potion`, `item helmet` (one), `item 1 bow for ninja, sura path b` (path `a`, `b` or `none`), `horse level 1` (1 to 30; who has as good a horse keeps his), `horse level next` (his horse goes up one level, with full bars; who has none, or one of level 30, is not paid), `add 1 to bells` (1 to 10, a number of the server), `notice "..." \| "..."` (the players of the map read it, once a minute at most, 100 letters) |
| | `pay helmet { }` | Pays in the middle, once ever (in a `daily` quest, once a round). It may also `set`, `add` and `go`. A `go` inside it ends the event: what is to be said after the payment stands in the step it goes to, and with `go hunt and talk` he reads it at once |
| | `finish last_prize { bonus life 100 }`, `bonus defence 50` | He keeps it for good. Such a payment has a name, a `finish` too, and its quest is done once. **No realm allows it until its options do**: `Game:Quests:Limits:LastingBonuses` names each bonus with the most that all the quests give together. The names: `life`, `mana`, `life_percent`, `mana_percent`, `vitality`, `intelligence`, `strength`, `dexterity`, `attack`, `defence`, `magic_attack`, `magic_defence`, `attack_speed`, `move_speed`, `cast_speed`, `critical`, `piercing`, `skill_damage`, `hit_damage`, `against_players`, `against_monsters`, `against_warriors`, `against_ninjas`, `against_suras`, `against_shamans`, `resist_warriors`, `resist_ninjas`, `resist_suras`, `resist_shamans`, `resist_swords`, `resist_two_handed`, `resist_daggers`, `resist_bells`, `resist_fans`, `resist_arrows`, `resist_magic`, `resist_hits` (less damage, in percent, from every plain hit and shot; not from skills) |
| | `boost attack 50 for 30 minutes` | In `finish` or `pay`: a bonus for a time, with the names of `bonus` and at most 24 hours. It starts when the prize is paid and runs as a potion's does; the same bonus given again replaces the one that runs, it does not add to it. The realm allows each name with the most of one prize (`Game:Quests:Limits:TimedBonuses`); as it comes, none. The last page of the offer names it ('Bonus: Attack +50, 30 min'), when the quest has one `finish`, and the chat says it when it is paid. A smaller prize, or one as big for less time, does not cut the one he has of the same name. It behaves as a potion's: death takes it off; it stays over a change of map and over a logout, with the time it had, which does not run while he is away; what strips the effects of potions strips it, the staff's `/affect_remove <player> all` too. A quest that `repeats` gives one only with a `take` in the same `finish` |
| | `take 2 claw`, `take 500 yang` | Inside `finish`, `pay` or `together`, in a talk: takes it from the bag, together with what else stands there. If he lacks any of it, nothing is taken, nothing is given and the talk ends: he reads the `otherwise { }` that follows the block, or the server's own line. Say in the talk what will be taken before you take it |
| | `together { }` | Takes something without giving a prize, as often as he comes: `take` and, with it, `set`, `add` and `go`. All of it happens or none |
| | `take 500 yang into paid`, `give back paid` | The first, inside `together`, remembers what was taken in a `saved paid yang`, added to what is there already, and `{paid}` says it. The second, inside `finish`, gives that back, once, whatever the price is by then. Nothing else sets it |
| | `finish { } otherwise { }` | What happens when it cannot be paid. Without it he reads `full` or `busy` |
| | `open skill_path window otherwise { }`, `set skill_path to a` | The choice of the skill path, once |
| In an `if` | `level`, `class`, `kingdom`, `skill_path`, `path_point` | About the player |
| | `horse_level > 0` | The level of his horse, 0 when he has none. `{horse_level}` in a text says it |
| | `horse_health > 10`, `horse_stamina > 10` | How full its bars are, from 0 to 100; 0 when he has no horse, and 0 of health when it is dead |
| | `mounted` | Yes while he is in the saddle |
| | `alignment < 0` | His alignment, as he sees it |
| | `training_ready` | Yes when the wait after his last training is over, or a scroll skips it |
| | `training_allowed`, `training_cost`, `skill_grade` | After a `choose skill`: whether his alignment is enough for it, what it takes from it (double when it is negative), and the grade, 1 to 10 and 11 for a perfect master. `{training_cost}` and `{skill_grade}` in a text say them, and `{skill}` the name of the skill |
| | `trained` | After a `train skill`: whether the grade went up |
| | `has helmet`, `has 3 claw`, `has 500 yang` | Counts what he carries and what he wears. What lies in an open trade, in his own shop or in the sash window does not count |
| | `now < ready_at`, `now >= ready_at` | If a moment is still to come, or has come. One that was never set has come |
| | `feast is on`, `feast is not on` | Whether the period is on |
| | `chance 30%` | True so many times in a hundred. Only in the `if` of an event, which is where it is rolled. Take first and roll after: put a `together { take ... }` before the `if`, so that nobody walks away from a bad roll with his things. **A roll that fails and changes nothing saves nothing**: he comes back and rolls again. For one try only, write it down before the `if`: `set rolled to yes`, and ask `if rolled` first |
| | `map is metin2_map_a1` | The map he is on, by its name in the realm's files. The check with `--data` says when there is no such map. With the name of a `place` of the script, `map is mill`, the map that place is on |
| | `done`, `done wolves`, `wolves`, `quest first_hunt is done` | The goals of the step, one of them, its count, another quest |
| In a text | `{wolves}`, `{left:wolves}`, `{count:wolves}` | How many are done, are left, are asked for |
| | `{left:wolves\|wolf\|wolves}` | One of two words: the first when the count is 1, the second for every other count, 0 too. It shows the word, not the number: there is an example below this table. Also `{wolves\|...\|...}` and `{tries\|...\|...}` |
| | `{tries}`, `{wait}` | A saved number, a named text |
| | `{left:ready_at}` | How long it is until a saved moment: `22 h`, `1 h 5 min`, and `0 min` when it has come |
| | `{left:feast}` | How long the period still lasts, `0 min` when it is not on |
| | `{item:potion}`, `{monster:wolf\|Lobos}`, `{npc:captain\|Capitão}`, `{key:skills\|...}`, `*strong*` | A name, with your own word for it after the `\|`. Without one it is the game's own name, which is for one: the check warns about `os {monster:wolf}`. It is also the same name in every language, so an English text wants its own words; with `--data` the check says which name would show |

**One or many.** A count can choose the word beside it, the first for 1 and the second for the rest:

```
captain: "{left:wolves|Falta|Faltam} {left:wolves} {left:wolves|lobo|lobos}." | "{left:wolves} {left:wolves|wolf|wolves} to go."
```

With 3 left he reads "Faltam 3 lobos." and with 1 left "Falta 1 lobo.".

**Who a kill counts for.** Without `alone`, a monster counts for who struck the last blow and for his party near it, and a Metin stone for every player or party that did at least 5% of the damage. With `alone` it counts for one player only: the one who did most of the damage, whoever struck last and whatever his party did. He is the one the drops belong to, so the rules are the same:

- the damage of a party is not added up: each player has his own;
- of two with as much, it is the one who hit first;
- who died, left the game, went to another map or is more than 50 m away does not count. It goes to the next one who is there, and who struck last is always there;
- a Metin stone is no exception: the one who did most of the damage counts whatever his share was. The 5% is asked only of a goal without `alone`. That is our choice.

**The server's own two lines.** To change what every quest says with a full bag and when the player is busy, make the file `data/quests/realm.json`:

```json
{
  "full": { "pt": "Não tens espaço para o que te quero dar.", "en": "You have no room for what I want to give you." },
  "busy": { "pt": "Acaba o que estás a fazer e fala comigo de novo.", "en": "Finish what you are doing and talk to me again." }
}
```

**Words that cannot be a name**: `level`, `class`, `kingdom`, `skill_path`, `path_point`, `party_size`, `now`, `done`, `rest`, `day`, `kind`, `quest`, `map`, `has`, `wears`, `near`, `chance`, `horse_level`, `horse_health`, `horse_stamina`, `mounted`, `alignment`, `skill_grade`, `training_ready`, `training_allowed`, `training_cost`, `trained`, `round_at`, `not`, `and`, `or`, `is`, `if`, `else`, `otherwise`, `yes`, `no`, `none`, `a`, `b`, `tell`, `page`, `choose`, `option`, `again`, `go`, `stop`, `set`, `add`, `finish`, `pay`, `together`, `take`, `yang`, `open`, `on`, `by`, `title`, `counter`, `letter`, `start`.

What an event changes is saved together, at its end or at a question. If the player walks away in the middle of a talk, nothing after the last answer happened. Lines after a `finish` are said only when it was paid.

### To change a quest that players are in

You may change texts, prizes and counts at any time. Names are different: the server keeps for each player the name of the step he is in, so when you change a name, say the old one after `was`. Before:

```
step wolves_hunt {
```

After:

```
step hunt was wolves_hunt {
```

Whoever was in `wolves_hunt` is now in `hunt` and loses nothing. It is the same for a saved name, `saved tries number 0 to 9 was attempts`, and for a payment, `pay helmet was old_helmet {`: without the `was`, a player who had the helmet already would get another one. When the old line of the payment ended in `saved as some_name {`, write that name: `pay helmet was saved as some_name {`. Do not use an old name for anything else in the same quest.

A goal and a `limit` say it before the colon: `goal wolves was dogs: kill 5 wolf`, `limit until was time_left: 30 minutes {`. When one old step is several now, a number that was saved with it tells which:

```
step hunt_low was hunt when part is 1 {
step hunt_high was hunt when part is 2 and way is 1 {
step hunt_rest was hunt {
```

The first line that fits is taken. The goals and limits of such steps may have the same old name.

A payment that had no name at all, because something else told that it was made, says what told it: `pay stone_30 was paid when step > 1 {`, `finish life_40 was paid when c2 is 1 {`, with `and` between several. When the player next comes in, who has those numbers has the payment, and then the numbers are forgotten. They are asked only once, and may not be names of the quest any more.

If you take a step out, whoever was in it is offered the quest again from the start; a quest that `repeats` keeps what `saved` holds. The same happens on a server that still has the old file. If your realm has more than one game server, stop them all, put the new file on each and start them again.

**A server that wants other words for a line** of a quest it did not write puts them in the texts file of the quest, under the name of the text. Write `@captain.hello` before a text to give it a name: `captain: @captain.hello "..." | "..."`. A text without a name cannot be replaced from outside.

## From a quest in JSON

Before the scripts a quest was a file `<id>.quest.json`. The server no longer reads one: the start stops, and it names each file. There is no command that converts it, because a quest is short and the texts move into the script. Write `<id>.quest` with the same id, check it, and take away the JSON file. A texts file `<id>.json` may go too, once its texts stand in the script; if it stays, it may hold only texts with a name that the script has.

A shipped quest that was switched off by a file with `"enabled": false` is a line in the options of the server now: `Game:Quests:Off`.

**Players keep what they saved** when three things keep their names: the id of the quest, the `id` of each step of the list `steps`, and the `flag` of each count (where there was no `flag`, the `id`), which is the name of the goal. Whoever was in the step `gather` with 3 claws is in `step gather` with 3 claws. To give one a better name, say the old one after `was`, as in [To change a quest that players are in](#to-change-a-quest-that-players-are-in).

| In JSON | In the script |
|---|---|
| `"npcs": { "smith": 20016 }`, and the numbers of monsters and items further down | `npc smith = 20016`, `monster wolf = 102`, `item claw = 30028`, at the top. Monsters and items had no names: choose them |
| the texts `title`, `counter`, `letter.<step>` | after the id in the line `quest`; `counter "..." \| "..."`; `letter "..." \| "..."` in the step |
| `start`: `npc`, `level` with `tooLow`, `after`, `repeat` with `rest` | `from smith`, `level 5 otherwise "..." \| "..."`, `after first_hunt`, `daily "..." \| "..."` |
| `pages`, `accept`, `notNow`, `declined` | `offer { }`, `accept`, `refuse`, `refused` |
| `"ask": false` | nothing: a script always asks before the quest begins |
| `start.flags` | a `saved` name that is set in `on accept` |
| a step of the kind `all`, with steps inside | one `step` with a `goal` for each of them. Only the name of the outer one is a step |
| `kill`, `partyKill`, `duel` | `goal wolves: kill 15 wolf`, `kill 1 metin with party of 2`, `finish duel level 10 other account` |
| `monstersByLevel` | `monster prey = by level { }`. A player in the middle of it keeps the monsters he had when the first monster of each line is the same |
| `deliver` | `goal claws: bring 5 claw to smith` |
| `talk`, `buy`, `equip`, `skillUp` | `goal talk smith`, `goal potion: buy 1 potion`, `goal worn: wear helmet`, `goal point: raise skill` |
| the `flag` of an `equip`, which says that the item was given once more | `saved replaced yes or no was old_flag`, a `pay` with a name for the second one, and `has helmet` to ask if he still holds it |
| `choose` with `options` | `choose { option ... { } }` in an `on talk`, or `open skill_path window` for the skill path |
| `called`, `own` | nothing: a monster that a boss called does not count. `alone` for the ones on which he did most of the damage |
| `shows`, `turnIn` with `text` | the text at the end of the `goal`; `back to smith "..." \| "..."` |
| `left`, `missing`, `where` | what he says in `on talk smith { if not done { ... stop } }`. `{0}` is `{left:wolves}` |
| `auto` with `tell` | `on done { tell "..." \| "..." go next_step }` |
| `gives` with `pages`, `full`, `busy` in a step | `pay helmet { item helmet go next_step }` |
| `drops` | `drop claw from wolf 20% up to 5` |
| `reward`: `xp`, `yang`, `items` with `classes` and `paths` | `finish { }` with `experience 3000` or `experience 5% of missing`, `yang 3000`, `item 1 bow for ninja, sura path b` |
| `serverFlag` | `server bells = "bell_{kingdom}"` at the top, and `add 1 to bells` in the `finish`. The word between the braces was `empire`; the number itself goes on |
| `notice` | `notice "..." \| "..."` in the `finish` |
| `late` | `if level < 5 { }` after the `finish` |
| `full`, `busy` | leave them out, or the lines `full` and `busy` at the top |

Try it with a character that was in the middle of the old quest: make a copy of your database first.

## A choice that is remembered

He chooses how to do it, the quest remembers, and the prize is another one. `way` is asked in a later talk, perhaps on another day.

```quest
// The mill loses sheep. The player hunts the wolves at once, or slays dogs for bait first
// and then needs fewer wolves. The straight way pays more yang.
quest mill_sheep "As Ovelhas do Moinho" | "The Sheep of the Mill"

npc captain = 20355
monster dog = 101
monster wolf = 102
item potion = 27001

saved way one of force = 1, bait = 2
saved asked number 0 to 9

counter "Faltam" | "Left"
full "Arranja espaço no inventário e volta." | "Make room in your bag and come back."

start {
    from captain
    level 5 otherwise "Volta quando tiveres nível 5." | "Come back when you are level 5."
    offer {
        captain: "O moinho perdeu 3 ovelhas esta semana. São lobos. Alguém tem de lá ir." | "The mill lost 3 sheep this week. It is wolves. Somebody has to go."
    }
    accept "Eu vou." | "I will go."
    on accept {
        go plan and talk
    }
}

step plan {
    goal talk captain "Decidir com o Capitão" | "Decide with the Captain"

    on talk captain {
        // the second time he is shorter with the player
        if asked > 0 {
            captain: "Então, já decidiste?" | "So, have you decided?"
        } else {
            captain: "Como os queres apanhar?" | "How do you want to catch them?"
        }
        add 1 to asked
        choose {
            option "À força." | "By force." {
                set way to force
                captain: "Então não percas tempo." | "Then lose no time."
                go wolves
            }
            option "Com isco." | "With bait." {
                set way to bait
                captain: "Esperto. Precisas de carne de cão." | "Clever. You need dog meat."
                go dogs
            }
            option "E quanto pagas?" | "And what do you pay?" {
                captain: "Yang a quem for já, poções aos outros." | "Yang if you go now, potions if not."
                again
            }
            // the last option is what closing the window answers
            option "Ainda não sei." | "I do not know yet." {
                captain: "Decide antes que faltem mais." | "Decide before more are gone."
            }
        }
    }
}

step dogs {
    goal meat: kill 2 dog "Cães para o isco" | "Dogs for the bait"

    on done {
        tell "Já tens carne que chegue para o isco." | "You have enough meat for the bait."
        go few_wolves
    }
}

step wolves {
    goal pack: kill 3 wolf "Lobos do moinho" | "Wolves of the mill"
    back to captain "Voltar ao Capitão" | "Return to the Captain"

    on talk captain {
        report()
    }
}

step few_wolves {
    goal baited: kill 1 wolf "Lobos no isco" | "Wolves at the bait"
    back to captain "Voltar ao Capitão" | "Return to the Captain"

    on talk captain {
        report()
    }
}

// both ways end in the same talk, so it is written once
piece report() {
    if not done {
        captain: "Ainda ouço uivos no moinho." | "I still hear howling at the mill."
        stop
    }
    if way is force {
        finish {
            experience 5000
            yang 2000
        }
        captain: "De frente, como antigamente." | "Head on, like in the old days."
    } else {
        finish {
            experience 5000
            item 5 potion
        }
        captain: "Cabeça primeiro, espada depois." | "Head first, sword later."
    }
}
```

## Two hunts at once, and a prize in the middle

Two goals side by side in any order, a payment that is made once whatever happens, and a second person who ends the quest.

```quest
// The Guard wants the road clear of dogs and wolves. He pays the player's potions first,
// and the Captain pays the rest.
quest clear_road "A Estrada Livre" | "The Clear Road"

npc guard = 20354
npc captain = 20355
monster dog = 101
monster wolf = 102
item potion = 27001

start {
    from guard
    level 5 to 30
    after first_hunt
    offer {
        guard: "Ninguém passa nesta estrada sem ser mordido. Trata dos cães e dos lobos." | "Nobody walks this road without a bite. Take care of the dogs and the wolves."
    }
    refused "Então vai pelo rio." | "Then go by the river."
}

step road {
    goal dogs: kill 2 dog "Cães da estrada" | "Dogs of the road"
    goal wolves: kill 2 wolf "Lobos da estrada" | "Wolves of the road"
    back to guard "Voltar ao Guarda" | "Return to the Guard"

    on talk guard {
        if not done {
            if done dogs {
                guard: "Os cães já lá vão. Faltam os lobos." | "The dogs are gone. The wolves are not."
            } else {
                guard: "Já trataste de {dogs} cães. Continua." | "You took care of {dogs} dogs. Go on."
            }
            stop
        }
        // paid once ever: if he is refused here he can talk again, and is never paid twice
        pay potions {
            item 5 potion
            go news
        } otherwise {
            guard: "Tens a mochila cheia. Eu espero." | "Your bag is full. I can wait."
        }
    }
}

step news {
    goal talk captain "Contar ao Capitão" | "Tell the Captain"
    letter "Conta ao Capitão que a estrada está livre." | "Tell the Captain the road is clear."

    on talk captain {
        captain: "Então a estrada está livre?" | "So the road is clear?"
        choose {
            option "Está." | "It is." {
                finish {
                    experience 4000
                    yang 1500
                }
                if level >= 20 {
                    captain: "Para ti não foi nada, pois não?" | "That was nothing to you, was it?"
                } else {
                    captain: "Assim é que se começa." | "That is how one begins."
                }
            }
            option "Deixa-me ver outra vez." | "Let me look again." {
                captain: "Vai, eu não saio daqui." | "Go, I am not going anywhere."
            }
        }
    }
}
```

## Things that fall and are brought

The claws fall only for whoever has the quest. He may bring them in several goes.

```quest
// The Smith needs 5 claws for a new blade. They fall from two kinds of wolves.
quest smith_claws "As Garras do Ferreiro" | "The Smith's Claws"

npc smith = 20016
monster wolf = 103, 104
item claw = 30028
item sword = 20
item dagger = 1001
item bow = 2010
item fan = 7010

counter "Garras" | "Claws"

start {
    from smith
    level 6
    offer {
        smith: "Preciso de {count:claws} garras de lobo para uma lâmina nova. Quando as tiveres, arrasta-as do inventário para cima de mim. Não precisas de as trazer todas de uma vez." |
            "I need {count:claws} wolf claws for a new blade. When you have them, drag them from your bag onto me. You need not bring them all at once."
    }
}

step gather {
    goal claws: bring 5 claw to smith "Garras de Lobo" | "Wolf Claws"
    drop claw from wolf 20% up to 5
    letter "Leva as garras ao Ferreiro." | "Bring the claws to the Smith."

    on talk smith {
        if not done {
            smith: "Faltam {left:claws}." | "{left:claws} to go."
            stop
        }
        finish {
            yang 5000
            item 1 sword for warrior, sura
            item 1 dagger for ninja path none, a
            item 1 bow for ninja path b
            item 1 fan for shaman
        }
        smith: "Chegam. Escolhi-te uma arma à medida." | "That is enough. I chose a weapon that suits you."
    }
}
```

## A hunt for each level

A quest that nobody gives. When the player reaches the level, or comes in with it already, a line with the title appears in his quest page, and a click on it opens the offer. No window opens by itself in the middle of a fight. All the hunts stand in one file, 48 at most, and each is a few lines:

```quest
// A hunt for each level from 3 to 5. They come by themselves, one after the other.
quest level_hunts "Caçada" | "Hunt"

monster dog = 101
monster wolf = 102
item potion = 27001

start {
    by itself
    offer {
        tell "Escolhe o que queres caçar. Depois já não mudas." | "Choose what to hunt. You cannot change it later."
    }
}

hunt 3: kill 3 dog "Cães" | "Dogs" or 2 wolf "Lobos" | "Wolves" {
    experience 10% of level 3
}

hunt 4: kill 4 dog "Cães" | "Dogs" or 3 wolf "Lobos" | "Wolves" {
    experience 2 to 5% of level 4
    yang 500 to 900
}

hunt 5: kill 5 wolf {
    item 5 potion
}
```

- `by itself` stands in the place of `from`. It is also good for a quest with steps: there the answers are the usual two, or a `choose` in `on accept`. Nobody is there, so what is said is a `tell`.
- `hunt 3: kill 3 dog or 2 wolf { }` is the hunt of level 3. He chooses one of the two kinds and cannot change it, also after a logout. With one kind only there is nothing to choose. The words after a monster are what the player reads. Without them it is the game's name for it.
- The title shows the level after it: "Caçada 3".
- One at a time: the next hunt comes when the last one is paid. Who is level 20 already gets them all, the lowest first.
- The prize is paid with the last kill. When his bag is full he keeps the hunt, and a click on its line pays it once there is room. So does his next login.
- `experience 10% of level 3` is a part of all that level 3 needs, whoever does the hunt: an old one pays by its own level. `yang 500 to 900` draws a number each time, and the offer shows the smaller one. It is drawn at each try to pay: when the bag was full, the click that pays draws again, and the number of the refused try is not kept.
- What his party kills near him counts too, as for every `kill`.
- More than 64: put the rest in a second file, with `after level_hunts` in its `start`.
- While players are in it you may change the prize, the count, the words and which kind stands first. A new hunt **below** the last one that somebody finished does not come to him, and one above it does, also when he had done them all. When you take a kind of monster out of a hunt, who was hunting it chooses again.

To try it: `--play-quest level_hunts.quest --data data`, then `letter`, `0`, `kill dog 3`, `level 4`. Without `--data` the terminal knows no experience table, and a part of a level is only a big number.

## A quest of a season

At a feast the Guard wants wax for his lanterns. The quest comes with the feast and goes with it, and next year it is there again. The dates are not in the script: they are in the [options of the server](../configuration/game.md#periods), under the name `halloween`. To have the feast next year, the operator changes the dates there and starts the server again.

```quest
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

- **Before and after the feast** the Guard says nothing of it to whoever has not begun, and there is no arrow over him for them. Both come within a second of its start and go at its end. Who is in the quest talks to him as before, and who has done it reads the line of `each time`. To have him say something to those who have not begun, write `during feast and 3 days after otherwise "..." | "..."`.
- **Who has begun when the feast ends** keeps the quest for three more days. He may hand in what he has, and is paid. After that he is as if he had not begun, and reads "O tempo desta missão acabou". Without `and 3 days after` he would stay in it all year, with a line in his quest page.
- **What he gathered stays in his bag** and counts next year. So it has to be his own work: ask for an item that the quest itself drops, or for one that the items' table lets nobody give away, lay on the ground, sell, store or put in a private shop. The check refuses another one, and warns of one that a shop, a drop table, a chest or a craft of the realm gives all year. A quest that `repeats` is free of both: it only exchanges one thing for another.
- **Once in each feast.** A restart opens nothing, and neither does another end date. A start date that is put later than the moment somebody accepted opens the quest again for him, with its prize.
- **A name that the options do not have stops the start of the server**, so leave last year's dates there. The quest rests until you write new ones.
- An item that every player may find during the feast is not a `drop` of a quest: write it in the options, in `Game:Periods:Drops`.

To try it: `--play-quest night_lanterns.quest --level 10`. The feast is on from the beginning. `period feast over` ends it, `wait 3 days` passes the days after it, and `period feast on` is the next year. `--check-quests data/quests --config appsettings.json` says whether the options have the period.

## A quest that begins with an item

A letter falls from a monster. Whoever uses it has a hunt, and is paid when it is done. The letter is gone, and with the next one he may do it again.

```quest
// An old letter asks for wolves. Each letter is one hunt.
quest old_letter "A Carta Antiga" | "The Old Letter"

item letter_of_old = 50307
monster wolf = 102

start {
    on use letter_of_old
    level 5 otherwise "Ainda não entendes o que está escrito." | "You do not understand yet what is written."
    repeats
    offer {
        tell "A carta pede a morte de 10 lobos. Aceitas?" | "The letter asks for the death of 10 wolves. Do you accept?"
    }
}

step hunt {
    goal wolves: kill 10 wolf alone "Abater Lobos" | "Slay Wolves"
    letter "Abate os lobos de que fala a carta." | "Slay the wolves of which the letter speaks."

    on done {
        finish {
            experience 500
            yang 1000
        }
        tell "Cumpriste o que a carta pedia." | "You did what the letter asked."
    }
}
```

- **The letter goes when he accepts**, in the same write as the first step: he has the letter or the quest, never both and never neither. It leaves the bag when that write is confirmed, a moment after the step begins, and until then nothing can be done with it. Without an `offer` nothing is asked, and it goes at once.
- **Whoever may not begin keeps it** and reads why: he is in the quest already, he is under the level (the text of `otherwise`), or the rest of the `start` does not suit him.
- **With `repeats` it may pay yang and experience**, which no other quest that repeats may: each prize costs an item. So the check looks at where the item comes from. It is an error when a shop sells it, when brewing, a smith or the Alchemist makes it, or when a quest that can be done again gives it. A quest that is done once may give one. What a shop sells is known only at the start of the server. The check also warns when the item comes from a chest, a dungeon's prize or a period's drop as well (`--check-quests` needs `--data` for the first two and `--config` for the third): that is allowed, and each of those is one more prize.
- **One item used** pays at most `Game:Quests:Limits:MaxYang`, counting what a shop pays for its items. That is the whole round: a quest that `repeats` pays in its `finish` only, and has no `pay` on the way. The experience of the prize is held to `MaxExperience`, and a part of the experience of a level to `MaxExperiencePercent`. There is no limit for a day: how many letters fall is yours to decide, in the drop tables, and the yang they make in a day is that number times the prize.
- `on accept` has no place here: the item always leads to the first step.

To try it: `--play-quest old_letter.quest --level 5`, then `bag letter_of_old 2` and `use letter_of_old`.

### An item that gives one of several hunts

Each item has a list. Whoever uses one gets a hunt of its list, each as likely, and does not know the prize before it is paid. The numbers and the items here only show the form.

```quest
// Mission books: each one is a hunt, drawn from its list, and a prize that nobody knows before.
quest mission_books "Livro de Missão" | "Mission Book"

item easy = 50307
item normal = 50308
item potion = 27001
item claw = 30028
monster wolf = 102
monster grey_wolf = 106
monster boar = 108
monster bear = 110

start {
    on use easy, normal
    level 10 otherwise "Ainda não entendes o que está escrito." | "You do not understand yet what is written."
    repeats
}

hunts easy alone {
    kill 35 wolf
    kill 20 boar
    kill 25 grey_wolf and 5 bear
    finish {
        pick 2, or all 10% {
            experience 5000 or 10000 or 20000
            yang 4000 or 8000
            item 1 claw or 5 potion
        }
    }
}

hunts normal alone {
    kill 40 bear "Ursos" | "Bears"
    kill 60 grey_wolf
    finish {
        experience 30000
        yang 12000
    }
}
```

- `on use` and `hunts` have the same names: one list for each item. There is no `step`, `hunt` or `saved` beside them, and all the lists together have at most 64 hunts.
- `kill 25 grey_wolf and 5 bear` asks for both; two kinds is the most. The words after a monster are what the player reads, and without them it is the game's name for it. `alone` holds for the whole list.
- The `finish` pays any hunt of its list. It holds `experience`, `yang`, `item`, `horse level`, `add` to a number of the server and `notice`, or one `pick` with the whole prize.
- `pick 2, or all 10% { }`: each line is a part of the prize. He gets two of them, each pair as likely, and one time in ten all. Leave out `, or all 10%` and it is always two. Between the `or` of a line one is drawn, each as likely.
- **One hunt at a time**, whichever item of the file gave it: that holds for all the lists of one file together. A second item is refused and stays in his bag. Two files with `hunts` know nothing of each other, and each gives him one, so books that must exclude each other belong in one file.
- **The hunt and the prize are drawn when he uses the item**, and saved in the same write. No page shows the prize. With a full bag, or more yang than he may hold, the prize waits: the hunt stays open, he reads that he cannot take it now and not what it is, and a click on it in his quest page or his next login pays the same prize, all of it or nothing.
- **Giving up** needs no line in the script. A click on the hunt in the quest page shows how far he is and asks, twice. The item is lost, and so is a prize that waits, which he is told. Closing the window goes on with the hunt.
- `--describe-quests` says what each item pays on average, "easy: 3 hunts, about 8167 experience and 4200 yang, an item 7 times in 10". Times the items that fall in a day, that is what they give to the realm.
- A hunt is saved by its list and its first monster, so lines may be added and moved. Whoever is in one that you take out is free, and his item is lost. The numbers of a prize hold for the hunts that are running too, and another line or `or` in a `pick` changes what they draw.

To try it: `--play-quest mission_books.quest --level 10`, then `bag easy 2`, `use easy` and `letter`.

## More

A longer script, with rides to places, hunts in the saddle and tests against the clock, is in [Training the horse](horse-training.md). One with things handed over one at a time, a wait and bonuses that last is [The Biologist](biologist.md). The reasons for the language, and the words still to come, are in [quest-language.md](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/quests/quest-language.md). What a prize may be at most, and what those limits do not look at, is in [quests-from-files.md](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/quests/quests-from-files.md).
