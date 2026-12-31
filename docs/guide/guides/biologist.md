# The Biologist

The Biologist asks for pieces of monsters, one at a time, and pays each level of them with a bonus that lasts. No table of the game comes with the server, so there is no Biologist until a realm writes one. This page is a whole script with two levels, to copy to `data/quests/biologist.quest` and to change. [Writing a quest](writing-quests.md) explains the words.

What a player does: he drags a piece onto the Biologist, who takes it, says if it was good, and wants no other for some hours. An elixir raises the chance of the next one. With all the pieces in, the Biologist asks for the stone of the level. The stone pays the box and the lasting bonus, and the next level begins.

| What | Where it stands in the script |
|---|---|
| The chance, 60 %, and with the elixir, 90 % | `examine`, once for all levels |
| The wait, 24 hours | `examine`, twice: after a good piece and after a spoiled one. For another wait at one level, or none, give it a piece of its own: with no wait, leave the two `set ready_at` lines out |
| How many pieces, from which monsters, how often they fall | the `goal` and the `drop` of `level_30` |
| Whether players may trade the pieces and the stones | `tradeable` at the end of each `drop`, as in the classic game. Without the word they are bound to who finds them |
| The box and the bonus | the `pay` or `finish` of `level_30_stone` |
| A choice of bonuses | one `option` for each, as in `level_40_stone`, each with a payment of its own name |

All the numbers of the script are invented.

**The bonuses must be allowed.** No script gives a lasting bonus until the options of the realm name it, with the most that all the scripts give together. In a choice every option counts, although a player gets one of them. For this page:

```json
{ "Game": { "Quests": { "Limits": { "LastingBonuses": { "life": 600, "defence": 50 } } } } }
```

**To add a level before anybody has finished.** Copy `before_40`, `level_40` and `level_40_stone`, and give the steps, the goals, the items and the payments new names. The last level ends in `finish`, every other one in `pay` with a `go`. A script has room for 16 levels. Add the new steps to the two `steps` blocks.

**To add a level later.** Write it as a script of its own, such as `biologist_50.quest`, with `after biologist` in its `start`, and the next one `after biologist_50`. Whoever has finished this script is done with it for good, so he would never see a level that is added here. The new script has the same person, its own pieces and its own `finish` with a name; its bonuses count with these in `LastingBonuses`.

**A server that had `biologist.json`.** That file is no longer read. The start stops while it is there and the realm has no `biologist.quest`, because players may have pieces and bonuses that only the file knew. Write the script, then take the file away. Each part of the file has its place in the script:

| In `biologist.json` | In the script |
|---|---|
| `npc`, `elixir` | `npc biologist`, `item elixir` |
| `acceptedPercent`, `acceptedWithElixirPercent`, `waitHours` | `examine` |
| `steps[].level` | the `level` of the `start` for the first one, `before_40` for the others |
| `steps[].piece`, `count`, `from`, `dropPercent` | the `goal` and the `drop` of `level_30`. The percent is a whole number |
| `steps[].stone`, `stoneFrom`, `stonePercent`, `box` | `level_30_stone` |
| `steps[].bonus`, `choices` | `bonus` in the payment, by [its name in the language](writing-quests.md) |

Nobody loses anything if the levels stay in the order of the file. The `was` lines read what the server saved for each player, so write them for every level:

| Line | What it reads |
|---|---|
| `step level_30 was open when step is 1 and part is 0`, `step level_30_stone was open when step is 1 and part is 1` | where he is. `step` is the number of the level in the file, from 1 |
| `step before_40 was open when step is 2 and part is 0 and got is 0 and wait is 0` | he finished the level before and has handed nothing in yet |
| `goal got_30 was got`, `saved ready_at time was wait`, `saved helped yes or no was boost` | the pieces that were accepted, the wait, the elixir |
| `pay stone_30 was paid when step > 1` | he had this level's bonus. With `step > 2` for the second level, and so on |
| `finish life_40 was paid when c2 is 1` | he had chosen the first bonus of the second level; `c2 is 2` is the second one |

## The script

```quest
// The Biologist examines pieces of monsters, one at a time, and keeps each of them, good or spoiled. Then he asks for the stone of the
// level and pays with a box and a bonus that lasts. The next level begins when the player is strong enough for it.
quest biologist "O Biólogo" | "The Biologist"

npc biologist = 20084
monster dog = 101
monster wolf = 102
item elixir = 50910
item sample_30 = 30001
item soul_30 = 30002
item box_30 = 30003
item sample_40 = 30011
item soul_40 = 30012

saved ready_at time was wait
saved helped yes or no was boost

full "Não tens espaço na mochila para o prémio. Faz espaço e volta a entregar." | "You have no room in your bag for the prize. Make room and hand it in again."

// he keeps the piece, and it is accepted 60 times in a hundred; after an elixir, 90
piece examine(sample, got) {
    if now < ready_at {
        biologist: "Ainda estou a examinar a última, por isso não fico com esta. Volta daqui a {left:ready_at}." | "I am still examining the last one, so I do not take this one. Come back in {left:ready_at}."
        stop
    }
    if helped and chance 90% or not helped and chance 60% {
        together {
            take 1 sample
            add 1 to got
            set helped to no
            set ready_at to now + 24 hours
        }
        biologist: "Aceite! Peças aceites: {got} de {count:got}." | "Accepted! Pieces accepted: {got} of {count:got}."
    } else {
        together {
            take 1 sample
            set helped to no
            set ready_at to now + 24 hours
        }
        biologist: "Esta peça estava estragada e perdeu-se. Peças aceites: {got} de {count:got}." | "This piece was spoiled and is lost. Pieces accepted: {got} of {count:got}."
    }
    if done {
        biologist: "Tenho todas as peças. Agora falta-me a pedra." | "I have all the pieces. Now I need the stone."
    } else {
        biologist: "Volta daqui a {left:ready_at}." | "Come back in {left:ready_at}."
    }
}

piece drink() {
    if helped {
        biologist: "Já tens um elixir ativo." | "You already have an active elixir."
        stop
    }
    if now < ready_at {
        biologist: "O elixir só serve quando já podes entregar uma peça. Volta daqui a {left:ready_at}." | "The elixir only helps when you can hand in a piece. Come back in {left:ready_at}."
        stop
    }
    together {
        take 1 elixir
        set helped to yes
    }
    biologist: "Bebeste o elixir: a próxima peça tem mais hipóteses de ser aceite." | "You drank the elixir: the next piece is more likely to be accepted."
}

piece how_it_goes(sample, got) {
    biologist: "Procuro {count:got} x {item:sample}. Peças aceites: {got}. Arrasta-as para cima de mim, uma de cada vez." | "I am looking for {count:got} x {item:sample}. Pieces accepted: {got}. Drag them onto me, one at a time."
    if now < ready_at {
        biologist: "Podes entregar a próxima daqui a {left:ready_at}." | "You can hand in the next one in {left:ready_at}."
    } else {
        biologist: "Podes entregar a próxima agora." | "You can hand in the next one now."
    }
    if helped {
        biologist: "O elixir está ativo: a próxima peça tem mais hipóteses de ser aceite." | "The elixir is active: the next piece is more likely to be accepted."
    }
}

piece wants_stone(soul) {
    biologist: "Tenho todas as peças. Falta-me: {item:soul}." | "I have all the pieces. I still need: {item:soul}."
}

start {
    from biologist
    level 30 otherwise "Volta quando fores nível 30." | "Come back when you reach level 30."
    offer {
        biologist: "Estudo os monstros desta terra. Traz-me {count:got_30} x {item:sample_30}, uma de cada vez: tenho de examinar cada peça, e algumas estão estragadas. Aceitas?" |
            "I study the monsters of this land. Bring me {count:got_30} x {item:sample_30}, one at a time: I have to examine each piece, and some are spoiled. Do you accept?"
    }
}

// ---- level 30

step level_30 was open when step is 1 and part is 0 {
    goal got_30 was got: hand 3 sample_30 to biologist "Levar {item:sample_30}" | "Bring {item:sample_30}"
    drop sample_30 from dog 5% up to 3 tradeable
    note "Voltar daqui a {left:ready_at}" | "Back in {left:ready_at}" if now < ready_at

    on hand sample_30 to biologist {
        examine(sample_30, got_30)
    }

    on talk biologist {
        how_it_goes(sample_30, got_30)
    }

    on done {
        set ready_at to none
        go level_30_stone
    }
}

step level_30_stone was open when step is 1 and part is 1 {
    goal stone_30_in: hand 1 soul_30 to biologist "Levar {item:soul_30}" | "Bring {item:soul_30}"
    drop soul_30 from dog 1% up to 1 tradeable

    on hand soul_30 to biologist {
        pay stone_30 was paid when step > 1 {
            take 1 soul_30
            item box_30
            bonus life 100
            go before_40 and talk
        }
    }

    on talk biologist {
        wants_stone(soul_30)
    }
}

// ---- level 40

step before_40 was open when step is 2 and part is 0 and got is 0 and wait is 0 {
    goal talk biologist "Falar com ele ao nível 40" | "Talk to him at level 40"

    on talk biologist {
        biologist: "O bónus do nível 30 é teu para sempre: mais 100 de vida." | "The bonus of level 30 is yours for good: 100 more life."
        if level < 40 {
            biologist: "Volta quando fores nível 40." | "Come back when you reach level 40."
            stop
        }
        go level_40 and talk
    }
}

step level_40 was open when step is 2 and part is 0 {
    goal got_40 was got: hand 5 sample_40 to biologist "Levar {item:sample_40}" | "Bring {item:sample_40}"
    drop sample_40 from wolf 5% up to 5 tradeable
    note "Voltar daqui a {left:ready_at}" | "Back in {left:ready_at}" if now < ready_at

    on hand sample_40 to biologist {
        examine(sample_40, got_40)
    }

    on talk biologist {
        how_it_goes(sample_40, got_40)
    }

    on done {
        set ready_at to none
        go level_40_stone
    }
}

step level_40_stone was open when step is 2 and part is 1 {
    goal stone_40_in: hand 1 soul_40 to biologist "Levar {item:soul_40}" | "Bring {item:soul_40}"
    drop soul_40 from wolf 1% up to 1 tradeable

    on hand soul_40 to biologist {
        biologist: "Escolhe o bónus permanente. Fica contigo para sempre." | "Choose your lasting bonus. It stays with you for good."
        choose {
            option "Mais 500 de vida" | "500 more life" {
                finish life_40 was paid when c2 is 1 {
                    take 1 soul_40
                    bonus life 500
                }
            }
            option "Mais 50 de defesa" | "50 more defence" {
                finish defence_40 was paid when c2 is 2 {
                    take 1 soul_40
                    bonus defence 50
                }
            }
            option "Agora não" | "Not now" {
                biologist: "Está bem. Nada foi levado." | "Very well. Nothing was taken."
                stop
            }
        }
        biologist: "O bónus é teu para sempre. Já fizeste tudo o que eu tinha para te pedir. Obrigado." | "The bonus is yours for good. You have done everything I had to ask of you. Thank you."
    }

    on talk biologist {
        wants_stone(soul_40)
    }
}

// ---- what is the same at every level

steps level_30, level_40 {
    on hand elixir to biologist {
        drink()
    }
}

steps level_30_stone, level_40_stone {
    on hand elixir to biologist {
        biologist: "O elixir ajuda só com as peças, e já tenho todas." | "The elixir only helps with the pieces, and I have them all."
    }
}
```
