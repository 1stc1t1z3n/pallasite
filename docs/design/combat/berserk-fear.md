# Berserk, Fear and Blessing

State: built. Sources: the German official wiki pages [Kampfrausch](https://de-wiki.metin2.gameforge.com/index.php/Kampfrausch) (Berserk) and
[Furcht](https://de-wiki.metin2.gameforge.com/index.php/Furcht) (Fear), and the English page [Blessing](https://en-wiki.metin2.gameforge.com/index.php/Blessing).
What a skill's row in the operator's table already gives stays there; the server adds only what a row cannot say.

| Skill | From the row | Added by the server |
|---|---|---|
| Berserk | attack and movement speed | plain hits and arrows on the user do more: 25 % times the skill power factor, rounded down (`Game:Battle:BerserkDamageTakenPercent`). That is 1, 12, 20 and 31 % at level 1, M1, G1 and P; the page measured about 1, 10, 20 and 30 |
| Fear | its time and its flag | plain hits and arrows on the holder do less, and arrows miss him: 30 % times the skill power factor, at most 90 (`Game:Battle:FearPercent`), which gives the page's 15, 24 and 37 % at M1, G1 and P (its 2 % at level 1 comes out as 1 %). Aggressive monsters of his level or lower do not start on him, unless immune to terror (they look again when Fear ends; one already after him goes on). With the option at 0 Fear does none of this |
| Blessing | defence against plain hits and shots (`RESIST_NORMAL`) | nothing: adding it here would count it twice |

- They count for the plain hits and arrows of monsters and players. Skills, a monster's magic shot, poison and fire are not touched.
- Only an arrow misses. A miss is shown as a dodge. Poison, stun and slow of the attacker's items are drawn before it, as before a dodge, so a missed hit may still afflict.
- With both on the two percentages multiply, and a hit of 1 or more stays at least 1.
- Order: after the critical, the piercing hit, the steal and the bonuses of the plain hit, together with the other percent steps, and before the
  mana shield and the cut of a foreign map. So the steal takes its share of the hit itself, and the spirit takes its share of what really arrives.
  A reflected hit is taken from the damage before these steps, as before.
- Both read the skill affect: a table whose Fear or Berserk row already changes damage by its own point should set the option to 0.
