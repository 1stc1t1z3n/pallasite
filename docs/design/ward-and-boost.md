# Ward and boost skills (the seventh and eighth)

Off by default: `Game:Skills:WardAndBoost`. Both are passive and count only when a player's skill hits another player.

## From the public wiki

[Ward Skill](https://en-wiki.metin2.gameforge.com/index.php/Ward_Skill), [Boost Skill](https://en-wiki.metin2.gameforge.com/index.php/Boost_Skill),
[Ward Manual](https://en-wiki.metin2.gameforge.com/index.php/Ward_Manual), [Boost Manual](https://en-wiki.metin2.gameforge.com/index.php/Boost_Manual),
[Ward Skill Book](https://en-wiki.metin2.gameforge.com/index.php/Ward_Skill_Book), [Soul Stone+](https://en-wiki.metin2.gameforge.com/index.php/Soul_Stone%2B).

- A ward takes a share off one skill: the player picks one with the Ward Manual. A boost adds a share to one skill of his own path; it needs the ward at P.
- Level 1 to M1 with skill points or books (more often failing before M1; from 17 it can jump to M1), M1 to G1 with books (55), G1 to P with the Soul Stone+.
- Ward: 1.2 % at level 1, 12 % at M1, 19.7 % at G1, 30 % at P. Boost: 0.8, 8, 13.1 and 20 %. Both are linear in the skill power table (the maximum at power 125).
- The Soul Stone+ costs alignment and waits as the Soul Stone does, and shares its wait.
- The Scroll of Fluid Training removes both.

## Numbers of the skills

The server's own, listed in `WardAndBoost.All`. The start fails if `skilltable.txt` has a row with one of them.

| Skill | Ward | Boost |
|---|---|---|
| Sword Spin (warrior A) | 221 | 231 |
| Spirit Strike, warrior (16, warrior B) | 222 | 232 |
| Ambush (ninja A) | 223 | 233 |
| Fire Arrow (ninja B) | 224 | 234 |
| Finger Strike (sura A) | 225 | 235 |
| Dark Strike (sura B) | 226 | 236 |
| Shooting Dragon (shaman A) | 227 | 237 |
| Summon Lightning (shaman B) | 228 | 238 |

The wiki's ninth, of the Lycan, is left out until that class exists. Levels travel in the skill level packet as any skill's (255 places): no packet changed.
Skill points go in with `/skillup <number>`.

## Our choices

- The share is taken on the hit after defence and resistances, boost first and then ward; poison and fire left by the skill are not touched.
- The manual gives level 1 and asks for a skill path, with no level requirement (none is published).
- Books: one number for the ward's and one for the boost's, whichever skill he has; 20 % before M1, the usual chance and wait after it.
- The Soul Stone+ draws as the Soul Stone does (no chance is published) and asks before it is used; it trains the only one that is at grand master.
- The removing scroll gives back the skill points put in, never what books taught.
- From 17, each level of a ward or a boost, by point or by book, can jump to M1, drawn as a class skill's. The certain Master after a Skill Reset Document does not apply.
- Forgetting all skills unlearns both, and every skill point of the levels comes back, theirs included. Choosing another path unlearns both and gives back no point, as it gives none for the class skills.
- While a skill reset or a Forgetting Book is being written, no manual is used and the path does not change.
- With the option off nothing learns them, they change no hit and are not sent to the client; the rows stay.

## The client needs

Names, descriptions and icons for the numbers above (the skill's own icon serves), the two passive places in its skill window, and the six items.
