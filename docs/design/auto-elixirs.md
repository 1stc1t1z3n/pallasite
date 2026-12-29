# Sun and Moon elixirs

A Sun Elixir gives back life by itself and a Moon Elixir gives back SP, out of a charge that each one holds. The charge is the first value of the
item: 1, 3, 7 and 10 million life for the sizes S, M, L and E, and 100 000, 300 000, 700 000 and 1 million SP
([Sun Elixir](https://en-wiki.metin2.gameforge.com/index.php/Sun_Elixir), [Potions](https://en-wiki.metin2.gameforge.com/index.php/Potions)).
A use from the bag switches it on or off ([Elixier der Sonne](https://de-wiki.metin2.gameforge.com/index.php/Elixier_der_Sonne_(M))). While it is on,
the server fills what is missing and takes it from the charge; an empty one stops
([Elixir del Sol](https://es-wiki.metin2.gameforge.com/index.php/Elixir_del_Sol_(M))). No merchant of the game sells them for yang: they come from
boxes, quests and the item shop, at the price the operator sets there (the same pages).

It gives all that is missing, less what is still flowing in, into the flow of the ordinary potions (at most 7 % of the maximum a second): at the
switch-on and then once a second, with no threshold. What is poured counts as used, and the potion bonus does not raise it. Nothing is drunk while
dead or stunned. One Sun and one Moon are on at a time: a second of the same kind switches the first off, which keeps what it has left. From a pile,
one is set apart into a free place first. While on, an elixir is not moved, traded, dropped, sold, stored or destroyed. A match refuses it and
switches it off; a duel and a war allow it. It stays on after a death and a logout. The last drink takes what is left, and the empty elixir goes.
No level and no wait. One whose row has no charge is not switched on, and is kept.

**Our choice:** one elixir drinks in a step of the server at most; nothing is drunk in a quiz; the amount used is written behind, at most every ten
seconds, at a switch and at the logout.

## What the client is given

No public source: socket 0 of the item says it is on, socket 1 how much is used (counting up) and socket 2 the whole charge, which is the item's
first value. A change goes out as an item update. While on there is an affect row, 534 for a Sun and 535 for a Moon, lasting 1 892 160 000 s with no
SP cost, its flag naming the item; point 0, but for the largest sizes, which add 1 % to the maximum (points 119 and 120). Switching off removes it.
