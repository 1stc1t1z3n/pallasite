# Duels by `/pvp` (S2-53)

Players duel as they know it from the original: one player types `/pvp <name>` (the client sends the chat command),
the other answers with `/pvp <name>` and the fight begins. Rules with their own terms (stakes, arenas, rounds) come
later as a separate system. This document is the rule set of the plain duel; `PvpManager` implements it.

## Rules

| Rule | Behaviour |
|---|---|
| Who can be challenged | Same map and inside the view distance (`Entity.VIEW_DISTANCE`). Also when answering. The original accepts any player in the game; that lets anybody be spammed from anywhere. |
| Same party | No duel can start between members of one party. The original starts it and then lets neither hit the other (a party never fights itself), a duel that cannot be fought. A duel already being fought stays fightable when its two players join one party afterwards. |
| Refusing | `/pvp_refuse <name>` (a chat command, no new packet). The challenged player refuses, the challenger takes the challenge back; the other is told, the duel state packet goes out with mode 0. It ends no duel that is being fought. |
| Challenge expiry | A challenge nobody answers lapses after 10 minutes (`ChallengeExpiry`, the classic game's one clock, told as minutes; one waiting challenge for each pair, and a challenge that was only sent is never a duel); both are told. The wait for revenge after a kill is not a challenge and lasts the 10 minutes of the duel. |
| Pause per asker | A player sends a new challenge at most once every 5 seconds (`AskerWait`), to anybody. Answering a challenge is not new and is not delayed. |
| Pause per asker and target | The same asker cannot challenge the same player again for 30 seconds (`PairWait`): a refusal or a lapse is not asked again at once. Other players are not held back by it. |
| Waiting challenges per asker | At most 3 at once (`MaxWaiting`); the fourth is refused with a text. A refusal, a lapse or an accept frees a place. |
| Not taking duels | `/pvp_block [on|off]` (without a word it switches). While on, nobody can send the player a new challenge and the asker is told that the player takes no duels; challenges already waiting lapse, a duel being fought goes on, and the player can still challenge. Kept while the server process runs, not saved with the account. |
| Answering in the same party | The party check runs again when a challenge is accepted: two who joined one party after asking cannot start the fight. |
| Who sees the packet | A waiting challenge (modes 1 and 3) and its refusal or lapse go to the two players only. Once it has been a fight, the duel packet goes to every player in the game, as in the original: onlookers need it for the name colours and attack keys, and for the end of the fight. |
| One waiting challenge per pair | Asking again while waiting changes nothing and tells the player so. |
| Idle | A duel ends after 10 minutes without a hit (`Expiry`); each hit keeps it alive. The timer is scheduled once, when the first fight begins, not when the challenge is sent: a challenge nobody answers leaves no 10 minute event behind. |

## What happens to a duel

| Case | Result | Why | Test |
|---|---|---|---|
| A player warps (teleport, other map, other core) | The duel ends. | A warp leaves the world, as logging out does: the despawn calls `PvpManager.Leave`. The partner and everyone see mode 0. | `PvpRulesTests.Duel_EndsWhenOneWarpsAsync` |
| A player logs out or loses the connection | The duel ends. | Same despawn. The original keeps it across a reconnect; ours does not (the VID changes). | `PvpRulesTests.Duel_EndsWhenOneLogsOutAsync`, `PvpManagerTests.Leaving_EndsTheDuel` |
| A waiting challenge and one of the two leaves | The challenge ends. | Same despawn. | `PvpManagerTests.Leaving_EndsAWaitingChallengeToo` |
| One player dies to a monster or to somebody who is not the partner | The duel goes on, nothing changes. It is no win for the partner and no murder for the killer. | As in the original. | `PvpRulesTests.Duel_GoesOn_WhenSomebodyElseKillsOneAsync`, `PvpManagerTests.DeathBySomebodyElse_LeavesTheDuelAsItWas` |
| One player dies to the partner | The partner wins; the duel waits for the loser's `/pvp` (revenge) for 10 minutes. No murder. | As in the original. | `PvpManagerTests.Kill_EndsTheFight_AndTheLoserTakesRevengeWithPvp` |
| A player enters a zone without PvP (`NON_PVP`) | The duel stays, no hit lands while either stands in it, and the attacker is told. The idle timer still runs. | A zone is a place, not an end of the duel. | `SafeZoneTests` (E2E, hits and skills) |
| The two move apart on the same map | The duel stays: leaving the view distance is running away, and the idle expiry ends it. | | No test: nothing ends the duel here. |

## What only the real client can confirm

- Whether the client's right-click menu or name-click sends `/pvp <name>` or `/pvp <vid>` (the command takes both);
  `/pvp_refuse` is typed by the player until the client gets a button for it.
- That the name colours follow mode 0 after a refusal or an expiry.

## Horse

A hit given to or taken from a player does not stop the horse by default. `Game:Horse:MountAfterPvpHitSeconds` (0 by default) refuses mounting for that many seconds after one (a hit on a monster does not count); a duel itself is allowed on horseback (`docs/design/characters/horse.md`).

- At most 5 challenges wait for the answer of one player (`MaxWaitingFor`); when a player turns the block on, the ones waiting for him are turned down and their senders told.
