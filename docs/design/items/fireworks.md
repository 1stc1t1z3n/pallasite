# Fireworks

State: **built**. A firework is a sight: it does nothing in the game.

Public page: [English wiki, Fire Crackers](https://en-wiki.metin2.gameforge.com/index.php/Fire_Crackers): six colours (purple, yellow, sky blue, red,
green and white), a right click lights one, and there is a Christmas one.

| Rule | Source |
|---|---|
| Six colours, items 50100 to 50105 in the order above, and the Christmas one, 50106 | the page; the numbers are those of the item table |
| The kinds the server sends, 7 to 12 and 13 | no public source |
| A use shows it to the user and to everybody who sees the user, and uses one up, with no message | our choice |
| One second between two of the same player, so that nobody floods those around | our choice |
| Refused, and the item kept, while dead, in the quiz hall, in an arena match and with a private shop open, as other uses are | our choice |

The server sends `TPacketGCCreateFly` with the kind of the firework (7 to 12 for the colours, 13 for Christmas) and the user as both ends; the client
picks where it bursts. The item table gives these items no kind or value that says which is which, so the list is in the settings:
`Game:Special:Fireworks` ([Game settings](../../guide/configuration/game.md)).
