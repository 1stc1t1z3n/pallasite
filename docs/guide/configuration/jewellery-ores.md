# Ore in jewellery

Rules: [docs/design/items/ore-in-jewellery.md](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/items/ore-in-jewellery.md). There are no options; the Mining Guide is `Game:Skills:MiningGuideId` ([game](game.md)).

## jewellery_ores.txt

In the data folder. One line for each ore: its item number, then the item numbers or ranges of the pieces it fits. `#` starts a comment. No file means no ore fits
any piece; a mistake stops the start with the line. Read once at the start.
A row that names what is not an ore or not jewellery, and a `MiningGuideId` that is not a free item of the data, are warned about at the start.

An invented example (the numbers are not the game's items):

```text
# ore   pieces
50601   14000-14009 16000-16009
50602   14020-14029
```

The diamond and the ores are the items the item data gives the use subtypes 20 and 21.
