# Kingdom languages

Kingdoms do not read each other's ordinary lines. A language skill, learnt from books, and the Language Ring lift it. Source: the Language Ring
page of the English and German Gameforge wikis (the ring), public pages ("understood in full at M1"). No public source for the shares, our choice.
`Game:Chat:KingdomLanguages` (on) turns the rule off.

## What changes

- Ordinary lines and whispers between kingdoms. Not shouts (their kingdom only), party or guild lines.
- Only letters change, one for one, capitals kept. An accented letter counts as its base letter; any other letter takes one of the table. "Name : ",
  digits, spaces and signs stay. Each kingdom has its own table (ours). The tables are simple substitutions: the rule is against eyes, not
  against programs.
- The link of an item stays, with the colour code right before it; its visible text changes like any text. A link is `|Hitem:`, five numbers in
  hex and up to seven pairs of a bonus (one byte, two digits at most) and its value (our bounds, no public source). Any other code is read as text.
- In the chat and the whispers a link is sent only in that shape, followed by its name and `|h`; a message with a link of any other shape is
  refused and uses up nothing (our choice, no public source). What the link names is not checked.
- The server makes the line: a reader who may not read it never gets it in clear. The kingdom field of the line is the reader's.

## How much is read

| Reader's level in the speaker's language | Letters left readable |
|---|---|
| 0 | 10 % |
| 1 | 20 % |
| 2 to 19 | in even steps up to 90 % |
| 20 (M1) | all |

The same line reads the same to everybody of one level.

## Who reads in full

The own kingdom; level 20; who wears the Language Ring; everybody, when the speaker wears it; staff, as reader and as speaker (our choice), also
while watching.

## The skills and the ring

- The skills are 126 (Shinsoo), 127 (Chunjo) and 128 (Jinno); their rows of the skill table are the realm's data.
- The ring is the effect `LanguageRing` of a `Game:Special:Kinds` entry. With no list of the realm's own: 70006, 70047 and 71005 to 71007.

## The books

`Game:Skills:LanguageBookStartId` (50311) and the two after it, in the order of the kingdoms; one book for every level up to 20.

| Rule | Value | Source |
|---|---|---|
| Chance of a read | the book's second value in percent; 0 or none: 35 % | no public source for the number |
| Cost | 20,000 experience of the current level at each reading (`SkillBookNeededExperience`); none at the last level, as the other books | the official wiki: Portuguese and German pages (it costs), English (it requires) |
| Wait | 18 to 30 hours after every reading, failed or not, for each language by itself (`SkillBookDelayMin`/`Max`) | the official wiki, English page |

The scroll that lifts a wait and the reading bonus work as with the other books. The book is used up whether the read succeeds or fails. It
is refused and kept: the own kingdom's, at level 20, while transformed, and without a skill school.
