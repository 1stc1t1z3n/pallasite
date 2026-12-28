# Kingdom languages

Kingdoms do not read each other's ordinary lines. A language skill, learnt from books, and the Language Ring lift it. Source: the Language Ring
page of the English and German Gameforge wikis (the ring), public pages ("understood in full at M1"). No public source for the shares, our choice.
`Game:Chat:KingdomLanguages` (on) turns the rule off.

## What changes

- Ordinary lines and whispers between kingdoms. Not shouts (their kingdom only), party or guild lines.
- Only letters change, one for one, capitals kept. An accented letter counts as its base letter. "Name : ", digits, spaces, signs and the codes
  of colours and links stay; the visible text of a link changes like any text. Each kingdom has its own table (ours).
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

- The skills are 126 (Shinsoo), 127 (Chunjo) and 128 (Jinno); their rows of the skill table are the realm's data. The books are
  `Game:Skills:LanguageBookStartId` (50311) and the two after it, in the order of the kingdoms; one book for every level up to 20, read as
  the other support books (experience, wait, 35 %). The item's own values are not read. Nobody learns the language of the own kingdom: a
  text says so and the book is kept.
- The ring is the effect `LanguageRing` of a `Game:Special:Kinds` entry, which names the realm's item.
