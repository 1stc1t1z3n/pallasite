# Berserk, Fear and Blessing

State: built. Sources: the official wiki pages [Berserk](https://en-wiki.metin2.gameforge.com/index.php/Berserk),
[Fear](https://en-wiki.metin2.gameforge.com/index.php/Fear) and [Blessing](https://en-wiki.metin2.gameforge.com/index.php/Blessing).
What a skill's row in the operator's table already gives stays there; the server adds only what a row cannot say.

| Skill | From the row | Added by the server |
|---|---|---|
| Berserk | attack and movement speed | direct hits on the user do 20 % more (`Game:Battle:BerserkDamageTakenPercent`). The page says the damage received rises and gives no number: our choice, no public source |
| Fear | its time and its flag | hits on the holder do less, and plain hits and shots miss him: 30 % times the skill power factor (`Game:Battle:FearPercent`), which is the page's 15, 24 and 37 % at M1, G1 and P (the page's 2 % at level 1 comes out as 1 %) |
| Blessing | defence against plain hits and shots (`RESIST_NORMAL`) | nothing: adding it here would count it twice |

- A direct hit is a plain hit, a shot or a skill's hit (also a magic one), from a player or a monster. Poison and fire are not.
- A skill's hit does not miss; only its damage is lowered. A monster's bolt is its plain hit, although it is dealt as magic damage, so it does miss. A hit that misses is shown as a dodge.
- Order: after the critical, the piercing hit, the steal and the bonuses of the plain or skill hit, together with the other percent steps, and before the
  mana shield and the cut of a foreign map. So the steal takes its share of the hit itself, and the spirit takes its share of what really arrives.
  A reflected hit is taken from the damage before these steps, as before.
- Both read the skill affect: a table whose Fear or Berserk row already changes damage by its own point should set the option to 0.
