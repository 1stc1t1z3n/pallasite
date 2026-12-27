# Emotions

State: built. Source: the Emotions tab of the official wiki ([Emotions](https://en-wiki.metin2.gameforge.com/index.php/Emotions)). Where it gives no
number or rule, ours says so.

## Who sees what
An emotion is a chat line of the COMMAND type, `<name> <vid> <target vid>`, the same bytes for the one who does it and for every player around him who
sees him. One who may not know the target (a hidden player) gets 0 for it.

## Emotions for two (`/kiss`, `/french_kiss`, `/slap`)
- The other is the target. Both must agree (wiki). Asking is the yes of the one who asks; the other is asked in a window: accept, refuse everybody,
  or refuse. `/emotion_allow <vid>` gives the yes beforehand, until the next login or map change.
- Kiss and french kiss only between a man and a woman (wiki), or between the two of a married pair, of any sex (ours: any two may marry,
  [marriage.md](marriage.md)). An engaged pair is not exempt. A slap between anybody.
- Ours: within 3 m; both alive, on foot, not hidden, not transformed, not in a duel, not right after a hit, and nothing open (trade, shop, storage,
  dialog). The answer has 15 s; the same player is not asked again for 30 s; one emotion a second.
- `/emotion_block [on|off]`, and the second answer of the question, take no emotion for two until the session ends. The client's option window has no box
  for emotions.
- One who blocks whispers (the option window's box) is asked nothing and told of no permission; who tries reads that he takes no emotions.
- `/emotion_allow` counts once for each player, at most 100 in a session and one a second; one who refuses emotions, or blocks whispers, is not told of it.

## Emotion Mask
The wiki says emotions need the Emotion Mask worn, but gives no item number. A `Game:Special:Kinds` entry with the effect `EmotionMask` names the items;
then every emotion asks for one. No such entry (the default): no mask is asked. The wiki frees the wedding map from the mask; there is no wedding map yet.

## What a client sends and shows
No packet of its own. The layouts are the packet classes in `src/Libraries/Pallasite.Protocol/Packets`.

### Client to server
Each is a chat line of the NORMAL type (CG `0x03`, `ChatIncoming`):

| Line | Meaning |
|---|---|
| `/dance1` to `/dance6`, `/clap`, `/cheer1`, `/cheer2`, `/congratulation`, `/forgive`, `/angry`, `/attractive`, `/sad`, `/shy`, `/cheerup`, `/banter`, `/joy` | an emotion alone |
| `/kiss`, `/french_kiss`, `/slap` | an emotion for two, on the current target |
| `/emotion_allow <vid>` | "I take the emotions of this player near me" (the Emotions button on a target) |
| `/emotion_block`, `/emotion_block on`, `/emotion_block off` | switch, set or clear "no emotions for two" |

The emotions for two have no argument: the other is the target the server holds, so select him first (CG `0x3D`, `TargetChange`).

### Server to client
- The emotion: a chat line of the COMMAND type (GC `0x04`, `ChatOutcoming`, vid 0, the empire of the one who does it) with the text
  `<name> <vid> <target vid>`, where `<name>` is the command without the slash, for example `french_kiss 101 102`. Sent to the one who does it and to
  those around who see him. Alone, `<target vid>` is his current target or 0. The client plays the motion of `<name>` on `<vid>`, facing the target for
  the ones for two. Hiding the weapon during it and cancelling it (space, change of weapon or armour) are the client's.
- The question, to the other one only: a quest window (GC `0x2D`, `QuestScript`, normal skin) with the script
  `<question>[ENTER][QUESTION 1;<accept>|2;<refuse everybody>|3;<refuse>]`.
- The answer: CG `0x1D` (`QuestAnswer`) with the index from 0: 0 accept, 1 refuse everybody, 2 refuse. Closing the window (Esc) must send the last
  index, 2. The client closes the window when it answers.
- No answer in 15 s: a `QuestScript` with the no-window skin and no page closes it.
- Every other message is a chat line of the information type, already in the player's language.

### Texts (PT / EN; `{0}` is a name, or the seconds)
| Where | PT | EN |
|---|---|---|
| question, kiss | {0} quer dar-te um beijo. | {0} wants to kiss you. |
| question, french kiss | {0} quer dar-te um beijo à francesa. | {0} wants to french kiss you. |
| question, slap | {0} quer dar-te uma bofetada. | {0} wants to slap you. |
| accept | Aceitar | Accept |
| refuse everybody | Recusar todos | Refuse everybody |
| refuse | Recusar | Refuse |
| asked | Pedido enviado a {0}. | You asked {0}. |
| not accepted | {0} não aceitou. | {0} did not accept. |
| no target | Esta emoção precisa de um alvo. | This emote needs a target. |
| same sex | Esse beijo só é possível entre um homem e uma mulher. | That kiss is only possible between a man and a woman. |
| too far | Estás demasiado longe. | You are too far away. |
| other cannot | {0} não pode agora. | {0} cannot do that now. |
| other refuses all | {0} não aceita emoções. | {0} takes no emotions. |
| asked too soon | Espera {0} s antes de voltares a pedir a este jogador. | Wait {0} s before asking this player again. |
| no mask | Precisas da Máscara de Emoções equipada. | You need to wear the Emotion Mask. |
| block on | Deixaste de aceitar emoções até saíres do jogo. | You take no more emotions until you leave the game. |
| block off | Voltas a aceitar emoções. | You take emotions again. |
| you allow | Permites as emoções de {0}. | You allow the emotions of {0}. |
| allows you | {0} permite as tuas emoções. | {0} allows your emotions. |

The sentences for one who is himself busy, dead, mounted, fighting or transformed are the server's common refusal texts.
