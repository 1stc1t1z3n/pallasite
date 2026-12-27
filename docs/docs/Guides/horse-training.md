# Training the horse

The Stable Boy raises a horse one level at a time. What comes with the server, `quests/shipped/horse_training.quest`, has the two big tests, for the levels 11 and 21. The levels between them are rides and hunts, and those are the realm's own: its maps, its places, its monsters. This page is a whole script with one of each kind, to copy to `data/quests/horse_training.quest` and to change. [Writing a quest](writing-quests.md) explains the words.

| Kind | What to write | Example below |
|---|---|---|
| A ride, in any order | `goal places: arrive gate, mill mounted`, one to 15 places | `ride_2`, for the levels 2 to 5 |
| A ride, one place after the other | the same with `in order mounted` | `ride_6`, for the levels 6 to 10 |
| A hunt | `goal dogs: kill 5 wild_dog alone mounted`, one short step for each level | `hunt_12`, `hunt_20` |
| A big test | several numbers behind one monster (`monster archer = 2105, 2107`) count together; minutes, price and lowest level stand where he says them | `big_11`, `big_21` |

**The places.** The script says `place gate = "training_gate_{kingdom}"` once. Where that is stands in the options, one for each kingdom:

```json
{
  "Game": {
    "Quests": {
      "Places": {
        "training_gate_shinsoo": { "Map": "metin2_map_a1", "X": 470000, "Y": 962500, "Radius": 600 },
        "training_gate_chunjo": { "Map": "metin2_map_b1", "X": 60000, "Y": 160000, "Radius": 600 },
        "training_gate_jinno": { "Map": "metin2_map_c1", "X": 960000, "Y": 270000, "Radius": 600 }
      }
    }
  }
}
```

These numbers and the monsters of the script are invented. A script that names a place the options do not have stops the start, and the message names the place.

**To add a level.** Copy a step, give it and its goal new names, say in `on accept` which level goes there, and add the level to the `if` of the `start`. Two rides for the same level: `if chance 50% {` before one of the two `go`.

**A server that had `horse_tests.json`.** That file is no longer read. The start stops while it is there and the realm has no `horse_training.quest` of its own, because players may be in the middle of a ride that only the file knew. Write the script, then take the file away. Each part of the file has its place in the script:

| In `horse_tests.json` | In the script |
|---|---|
| `rides[].levels` | the `if horse_level` in `on accept` |
| `rides[].map`, `points`, `radius` | `Game:Quests:Places` |
| `rides[].ordered` | `in order` |
| `hunts[]` | a step such as `hunt_12` |
| `tests[]` | `big_11` and `big_21`: the count and the monsters in the goal, the minutes in `limit`, the price in `bigwait`, the lowest level in `big_test_11` |

Nobody loses anything: a big test, a report and a wait go on where they were. Who was in a ride or a hunt begins it again and keeps his medal and his wait, as after any login. Do not take out the `was` lines nor rename `wait`, `target` and `ready`.

## The script

```quest
// The Stable Boy trains the horse, from level 2 to 21, once a day. Levels 2 to 10 are rides, 12 to 20 are hunts in the saddle, and 11
// and 21 are the big tests. A ride or a hunt that fails costs nothing but the wait. One that is done is half a chance for the level.
quest horse_training "Treino do Cavalo" | "Horse Training"

npc boy = 20349
monster wild_dog = 101
monster wolf = 102
monster archer = 2105, 2107
monster demon = 1002
item medal = 50050
item picture = 50051
item armed_book = 50052
item military_book = 50053
item manual = 50060

// another place in each kingdom: training_gate_shinsoo, training_gate_chunjo and training_gate_jinno in Game:Quests:Places
place gate = "training_gate_{kingdom}"
place mill = "training_mill_{kingdom}"
place bridge = "training_bridge_{kingdom}"

saved wait time
saved target number 0 to 30
saved ready time

text need_medal = "Precisas de uma Medalha de Cavalo." | "You need a Horse Medal."
text need_picture = "Falta-te a Miniatura do Cavalo." | "You lack the Horse Picture."
text need_armed_book = "Falta-te o Livro do Cavalo Armado." | "You lack the Armed Horse Book."

full "Faz espaço na mochila para o que te vou dar." | "Make room in your bag for what I give you."

piece big_test_11() {
    if level < 35 {
        boy: "Precisas de nível 35." | "You need level 35."
        stop
    }
    horse_is_alive()
    if not has picture {
        boy: need_picture
        stop
    }
    if not has medal {
        boy: need_medal
        stop
    }
}

piece big_test_21() {
    if level < 50 {
        boy: "Precisas de nível 50." | "You need level 50."
        stop
    }
    horse_is_alive()
    if not has armed_book {
        boy: need_armed_book
        stop
    }
    if not has medal {
        boy: need_medal
        stop
    }
}

piece horse_is_alive() {
    if horse_health is 0 {
        boy: "O teu cavalo tem de estar vivo." | "Your horse must be alive."
        stop
    }
}

// the horse changed while he was at it, so the level he came for is not the next one any more
piece other_horse() {
    boy: "O nível do teu cavalo mudou entretanto: este teste já não conta." | "The level of your horse has changed since: this test does not count any more."
    go start
}

// what he says in a test that is still open, and the way out of it
piece give_up(so_far, lost) {
    boy: so_far
    choose {
        option "Desistir do teste" | "Give up the test" {
            boy: lost
            go start
        }
        option "Fechar" | "Close" {
            stop
        }
    }
}

// what a ride or a hunt asks before it begins
piece can_train() {
    if not mounted {
        boy: "Tens de estar montado." | "You must be riding."
        stop
    }
    if horse_level < 10 and map is not gate {
        boy: "O percurso para este nível não é neste mapa. Fala com o Rapaz do Estábulo da tua aldeia." | "The ride for this level is not on this map. Talk to the Stable Boy of your village."
        stop
    }
    if horse_health <= 10 or horse_stamina <= 10 {
        boy: "O teu cavalo tem de ter mais de 10 % de vida e de resistência." | "Your horse needs more than 10 % of health and stamina."
        stop
    }
    if not has medal {
        boy: need_medal
        stop
    }
    if now < wait {
        boy: "Ainda não podes fazer outro teste. Tempo que falta: {left:wait}." | "You cannot take another test yet. Time left: {left:wait}."
        stop
    }
}

piece failed() {
    tell "O teste falhou. A medalha e a espera ficam como estavam." | "The test failed. The medal and the wait stay as they were."
    go start
}

piece moved() {
    tell "Foste levado para outro sítio: o teste terminou." | "You were taken somewhere else: the test is over."
    go start
}

piece passed() {
    tell "Fizeste o teste: fala com o Rapaz do Estábulo." | "The test is done: talk to the Stable Boy."
    go back
}

piece training() {
    give_up("O teste ainda não acabou." | "The test is not over yet.", "O teste falhou. A medalha e a espera ficam como estavam." | "The test failed. The medal and the wait stay as they were.")
}

start {
    from boy
    repeats
    // the levels of the horse that have a test below: here there is none for 13 to 19
    if horse_level > 0 and horse_level < 12 or horse_level is 19 or horse_level is 20

    offer {
        if horse_level is 10 {
            big_test_11()
            boy: "O grande teste: abate {count:archers} {monster:archer|arqueiros} em 30 minutos. Os do teu grupo contam. Fico com uma Medalha de Cavalo quando começares, passes ou não.{p}Depois são 500.000 Yang e a Miniatura do Cavalo." |
                "The big test: slay {count:archers} {monster:archer|archers} in 30 minutes. Your party's count. I take a Horse Medal when you begin, whether you pass or not.{p}Then it is 500,000 Yang and the Horse Picture."
        } else if horse_level is 20 {
            big_test_21()
            boy: "O grande teste: abate {count:demons} {monster:demon|Arqueiros Demónio} em 30 minutos. Os do teu grupo contam. Fico com uma Medalha de Cavalo quando começares, passes ou não.{p}Depois são 1.000.000 Yang e o Livro do Cavalo Armado." |
                "The big test: slay {count:demons} {monster:demon|Demon Archers} in 30 minutes. Your party's count. I take a Horse Medal when you begin, whether you pass or not.{p}Then it is 1,000,000 Yang and the Armed Horse Book."
        } else {
            can_train()
            boy: "Queres treinar o teu cavalo? Não podes desmontar antes do fim. A Medalha de Cavalo só a levo se ele subir de nível." |
                "Do you want to train your horse? You must not get off before the end. I take the Horse Medal only if it gains a level."
        }
    }

    on accept {
        if horse_level is 10 {
            big_test_11()
            boy: "O grande teste começa agora: {count:archers} abates em 30 minutos. Contam os do teu grupo. Fico com a medalha." | "The big test begins now: {count:archers} kills in 30 minutes. Your party's count. I take the medal."
            together {
                take 1 medal
                set target to 11
                go big_11
            } otherwise {
                boy: need_medal
            }
        }
        if horse_level is 20 {
            big_test_21()
            boy: "O grande teste começa agora: {count:demons} abates em 30 minutos. Contam os do teu grupo. Fico com a medalha." | "The big test begins now: {count:demons} kills in 30 minutes. Your party's count. I take the medal."
            together {
                take 1 medal
                set target to 21
                go big_21
            } otherwise {
                boy: need_medal
            }
        }
        can_train()
        if horse_level < 10 {
            set wait to now + 12 to 24 hours
            if horse_level < 5 {
                boy: "O teste começou: cavalga até {count:places} sítios sem desmontar, por qualquer ordem." | "The test has begun: ride to {count:places} places without getting off, in any order."
                go ride_2
            }
            boy: "O teste começou: cavalga até {count:course} sítios sem desmontar, pela ordem dada." | "The test has begun: ride to {count:course} places without getting off, in the given order."
            go ride_6
        }
        set wait to now + 16 to 32 hours
        boy: "O teste começou. Não desmontes." | "The test has begun. Do not get off."
        if horse_level is 11 {
            go hunt_12
        }
        go hunt_20
    }
}

// ---- the rides

// levels 2 to 5
step ride_2 {
    goal places: arrive gate, mill mounted "Cavalgar até aos sítios" | "Ride to the places"

    on counted places {
        tell "Feito: {places} de {count:places}." | "Done: {places} of {count:places}."
    }

    on dismount or logout {
        failed()
    }

    on placed {
        moved()
    }

    on talk boy {
        training()
    }

    on done {
        passed()
    }
}

// levels 6 to 10
step ride_6 {
    goal course: arrive gate, bridge, mill in order mounted "Cavalgar até aos sítios" | "Ride to the places"

    on counted course {
        tell "Feito: {course} de {count:course}." | "Done: {course} of {count:course}."
    }

    on dismount or logout {
        failed()
    }

    on placed {
        moved()
    }

    on talk boy {
        training()
    }

    on done {
        passed()
    }
}

// ---- the hunts

step hunt_12 {
    goal dogs: kill 5 wild_dog alone mounted "Abater {monster:wild_dog|Cães}" | "Slay {monster:wild_dog|Dogs}"

    on counted dogs {
        tell "Feito: {dogs} de {count:dogs}." | "Done: {dogs} of {count:dogs}."
    }

    on dismount or logout {
        failed()
    }

    on talk boy {
        training()
    }

    on done {
        passed()
    }
}

step hunt_20 {
    goal wolves: kill 20 wolf alone mounted "Abater {monster:wolf|Lobos}" | "Slay {monster:wolf|Wolves}"

    on counted wolves {
        tell "Feito: {wolves} de {count:wolves}." | "Done: {wolves} of {count:wolves}."
    }

    on dismount or logout {
        failed()
    }

    on talk boy {
        training()
    }

    on done {
        passed()
    }
}

// the ride or the hunt is done: half a chance. At the levels 10 and 20 the next test need not wait
step back {
    goal talk boy "Dar conta do teste" | "Report the test"

    on talk boy {
        // the levels after 10 and 20 are the big tests': no ride gives them
        if horse_level is 0 or horse_level is 10 or horse_level is 20 {
            other_horse()
        }
        horse_is_alive()
        if not has medal {
            boy: need_medal
            stop
        }
        if chance 50% {
            if horse_level is 9 or horse_level is 19 {
                set wait to none
            }
            finish {
                take 1 medal
                horse level next
            }
            boy: "O teu cavalo subiu para o nível {horse_level}." | "Your horse is now level {horse_level}."
        } else {
            set wait to none
            boy: "Não foi desta. Podes tentar outra vez quando quiseres." | "Not this time. You can try again when you want."
            go start
        }
    }
}

// ---- the big tests

step big_11 was big when target is 11 {
    goal archers was kills: kill 100 archer "Abater {monster:archer|Arqueiros}" | "Slay {monster:archer|Archers}"
    letter "Abate-os antes que o tempo acabe. Os do teu grupo contam." | "Slay them before the time is over. Your party's count."

    limit until_11 was until: 30 minutes {
        tell "O tempo acabou. A medalha perdeu-se." | "Time is up. The medal is lost."
        go start
    }

    on talk boy {
        give_up("{archers} de {count:archers}. Tempo que resta: {left:until_11}." | "{archers} of {count:archers}. Time left: {left:until_11}.", "Desististe. A medalha perdeu-se." | "You gave up. The medal is lost.")
    }

    on done {
        tell "Passaste! Fala com o Rapaz do Estábulo." | "You passed! Talk to the Stable Boy."
        go bigdone
    }
}

step big_21 was big when target is 21 {
    goal demons was kills: kill 300 demon "Abater {monster:demon|Arqueiros Demónio}" | "Slay {monster:demon|Demon Archers}"
    letter "Abate-os antes que o tempo acabe. Os do teu grupo contam." | "Slay them before the time is over. Your party's count."

    limit until_21 was until: 30 minutes {
        tell "O tempo acabou. A medalha perdeu-se." | "Time is up. The medal is lost."
        go start
    }

    on talk boy {
        give_up("{demons} de {count:demons}. Tempo que resta: {left:until_21}." | "{demons} of {count:demons}. Time left: {left:until_21}.", "Desististe. A medalha perdeu-se." | "You gave up. The medal is lost.")
    }

    on done {
        tell "Passaste! Fala com o Rapaz do Estábulo." | "You passed! Talk to the Stable Boy."
        go bigdone
    }
}

step bigdone {
    goal talk boy "Dar conta do teste" | "Report the test"

    on talk boy {
        set ready to now + 8 to 16 hours
        go bigwait and talk
    }
}

step bigwait {
    goal talk boy "Receber o cavalo" | "Receive the horse"
    letter "O Rapaz do Estábulo está a preparar o teu cavalo." | "The Stable Boy is preparing your horse."

    on talk boy {
        if now < ready {
            boy: "Está bem. O teu cavalo ainda precisa de {left:ready}." | "Very well. Your horse still needs {left:ready}."
            stop
        }
        if target is 11 {
            if horse_level is not 10 {
                other_horse()
            }
            horse_is_alive()
            if not has 500000 yang or not has picture {
                boy: "Precisas de 500.000 Yang e da Miniatura do Cavalo." | "You need 500,000 Yang and the Horse Picture."
                stop
            }
            finish {
                take 500000 yang
                take 1 picture
                item armed_book
                horse level next
                set wait to none
            }
        } else {
            if horse_level is not 20 {
                other_horse()
            }
            horse_is_alive()
            if not has 1000000 yang or not has armed_book {
                boy: "Precisas de 1.000.000 Yang e do Livro do Cavalo Armado." | "You need 1,000,000 Yang and the Armed Horse Book."
                stop
            }
            finish {
                take 1000000 yang
                take 1 armed_book
                item military_book
                item manual
                horse level next
                set wait to none
            }
        }
        boy: "O teu cavalo subiu para o nível {horse_level}." | "Your horse is now level {horse_level}."
    }
}
```
