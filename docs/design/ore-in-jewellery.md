# Refined ore in jewellery, and the Mining Guide

Status: built. It completes what `mining.md` listed as not built.

Public pages: [Mining](https://en-wiki.metin2.gameforge.com/index.php/Mining), [Bergbau](https://de-wiki.metin2.gameforge.com/index.php/Bergbau).
What no page gives is marked **our choice**.

## The piece

Bracelets, necklaces and earrings. The English page lists belts too; this server has no belt yet. A piece with a time limit takes no diamond and no ore (**our
choice**: its end is kept where the ores would be).

The three socket values of the piece are: places filled (0 to 3), places open (0 to 3), seconds left of the newest ore. The clock lives in the piece, so it goes
with it through the bag, the storage, trade and the market, and no database change is needed.

## Diamond and ore

Both are used on a piece in the bag. A refusal keeps the item: not jewellery, the piece worn, a bound diamond or ore on a piece that can be traded, three places already open (diamond), three ores, no free place or
the wrong ore (ore).

- **Diamond**: opens a place half the time; it is lost either way and the piece is untouched otherwise. At most 3 places. The page says it can fail; 50 % is
  **our choice**.
- **Ore**: 90, 80 and 70 % for the first, second and third (**our choice**). A failure loses only that ore.
- The ore must be of the piece's material (copper ore in copper jewellery, and so on: both pages for the matching ore, the list is in the operator's table).

## The bonus

Only the piece's own fixed bonuses, never the added ones. One, two and three ores add 10, 20 and 40 % (the pages give 10, 10 and 20 % for the places; adding them
up is **our choice**), cut down, and at least 1, 2 and 3 (**our choice**). A bonus of 5 gives 6, 7, 8; one of 180 gives 198, 216, 252. A bonus that is a skill
is left out.

## The clock

24 hours with one ore, 12 with two, 6 with three: 42 hours for a full piece (the English page). At the end one ore goes, its place stays open, and the next starts
with its full time. A new ore that goes in starts the clock again.

It runs only while the piece is worn and the player is in the game. The time is taken off in memory and the piece is written when it is taken off, at logout and
at a map change, and when an ore ends (**our choice**). A piece taken off is charged the started second whole. A crash gives back at most the time since the last write.

An upgrade, and a failed one that only lowers, keep the three values. A destroyed piece takes them with it. Changing the added bonuses does not touch them.

Socket values that no diamond or ore wrote (more places filled than open, more than 3, a time above that of the ore) read as none, with one warning.

## Data

- `jewellery_ores.txt` in the data folder: which ore fits which piece. Without it no ore fits.
- The diamond and the ores are the items of the item data with the use subtypes 20 (opens a place) and 21 (goes into one).

## Mining Guide

The only book of the Mining skill, from 0 to 40, one level for each successful read.

- A read works half the time, three in four with the reading scroll; the book is used up either way; then 18 to 30 hours of wait of its own. It asks for 20,000
  experience in hand and takes none. Refused, the book kept: transformed, at 40. All **our choice**.
- The item is `Game:Skills:MiningGuideId` (50600, **our choice**; 0: none).
- The effect is the chance of a dig, as `mining.md` has it: 1 point for every 4 levels or part of them up to 36, 10 from 37, 11 at 40.

The two pages differ. The English one says one book serves every level and a higher skill gives more ore per dig; the German one counts 41 books and says the
skill raises the chance of success. We follow the English page for the book and the German one for the effect.

## To check on a client

- That it reads the three socket values as above when it draws a piece's tooltip (not proven), and what it shows while the piece is worn: the server does not send
  the piece again every minute.
- That dragging a diamond or an ore onto a piece sends the use-item-on-item packet.
