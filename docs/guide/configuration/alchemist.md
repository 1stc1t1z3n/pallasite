# The Alchemist

Rules: [docs/design/items/alchemist.md](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/items/alchemist.md). A player drags a piece of equipment onto the Alchemist; after a question the piece is destroyed and Energy Fragments may come. A click on him makes an Energy Crystal of them, which adds a share of the worn bonuses for a time. It is set by the data file `alchemist.json` alone: there are no options.

## alchemist.json

In the data folder, with the other data files. No file means nobody takes anything. Read once at the start; a mistake stops the start with the reason.

The numbers below are invented: write the ones of your realm.

```json
{ "npcs": [ 9001 ], "fragment": 27500, "playerLevel": 35,
  "amounts": [ 1, 2, 3, 4, 6, 8, 10, 15 ],
  "bands": [ { "fromLevel": 35, "percent": [ 20, 12, 8, 5, 3, 1, 1, 0 ] },
             { "fromLevel": 50, "percent": [ 12, 13, 12, 10, 8, 5, 3, 2 ] },
             { "fromLevel": 70, "percent": [ 5, 8, 12, 15, 15, 12, 8, 5 ] } ] }
```

|Field|Notes|
|---|---|
|`npcs`|The persons who take pieces, each a monster of the table. Their shop, if they have one, opens on a click, or from the menu when there is a crystal|
|`fragment`|The item he gives, an item of the table; it must stack when an amount is above 1|
|`playerLevel`|The level a player needs, 1 to 250|
|`amounts`|The possible numbers of fragments, each from 1 to one stack (200)|
|`bands`|By rising `fromLevel`, the level the item table asks for the piece; a piece below the first one is not taken. `percent` has the chance of each amount, in the order of `amounts`; what is missing to 100 is the chance of nothing|

He takes weapons (not arrows), armours, helmets, shields, shoes, bracelets, necklaces and earrings that are not bound and can be given away.

A keeper of `shops.tsv` that sells a piece the Alchemist would take is named in a warning at the start, with the yang one fragment would cost that way.

## The crystal

Without `crystal` in the file nobody makes or uses one. Only `item` must be written; the rest is as below when it is left out.

```json
"crystal": { "item": 27501, "fragments": 30, "yang": 1000, "chance": 30, "seconds": 7200,
             "strengths": [ { "percent": 1, "share": 5 }, { "percent": 3, "share": 10 }, { "percent": 5, "share": 45 },
                            { "percent": 7, "share": 25 }, { "percent": 10, "share": 15 } ] }
```

|Field|Notes|
|---|---|
|`item`|The crystal: an item of the table of the type `BLEND` (27) that stacks, or the start stops|
|`fragments`|1 to 2000 of `fragment`|
|`yang`|0 to 1000000000|
|`chance`|In percent, 0 to 100, after a character's first try, which always works|
|`seconds`|How long it runs, in the game only, 1 to 604800|
|`strengths`|Each `percent` from 1 to 100, none twice, with its `share` of 100; the shares add up to 100|

`playerLevel` counts for making and using. A crystal whose percent is no longer listed does nothing and is kept; a longer time than `seconds` is cut to it.

