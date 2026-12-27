# The Alchemist

Rules: [docs/design/alchemist.md](../../design/alchemist.md). A player drags a piece of equipment onto the Alchemist; after a question the piece is destroyed and Energy Fragments may come. It is set by the data file `alchemist.json` alone: there are no options.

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
|`npcs`|The persons who take pieces, each a monster of the table. A click still opens their shop, if they have one|
|`fragment`|The item he gives, an item of the table; it must stack when an amount is above 1|
|`playerLevel`|The level a player needs, 1 to 250|
|`amounts`|The possible numbers of fragments, each from 1 to one stack (200)|
|`bands`|By rising `fromLevel`, the level the item table asks for the piece; a piece below the first one is not taken. `percent` has the chance of each amount, in the order of `amounts`; what is missing to 100 is the chance of nothing|

He takes weapons (not arrows), armours, helmets, shields, shoes, bracelets, necklaces and earrings that are not bound and can be given away.

A keeper of `shops.tsv` that sells a piece the Alchemist would take is named in a warning at the start, with the yang one fragment would cost that way.
