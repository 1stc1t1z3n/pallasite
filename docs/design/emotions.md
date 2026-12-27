# Emotions

State: built. Source: the Emotions tab of the official wiki ([Emotions](https://en-wiki.metin2.gameforge.com/index.php/Emotions)). Where it gives no
number or rule, ours says so.

## Who sees what
An emotion is a chat line of the COMMAND type, `<name> <vid> <target vid>`, the same bytes for the one who does it and for every player around him who
sees him.

## Emotions for two (`/kiss`, `/french_kiss`, `/slap`)
- The other is the target. Both must agree (wiki). Asking is the yes of the one who asks; the other is asked in a window: accept, refuse, or refuse
  everybody. `/emotion_allow <vid>` gives the yes beforehand, until the next login or map change.
- Kiss and french kiss only between a man and a woman (wiki). A slap between anybody.
- Ours: within 3 m; both alive, on foot, not hidden, not transformed, not in a duel, not right after a hit, and nothing open (trade, shop, storage,
  dialog). The answer has 15 s; the same player is not asked again for 30 s; one emotion a second.
- `/emotion_block [on|off]`, and the third answer of the question, take no emotion for two until the session ends. The client's option window has no box
  for emotions.

## Emotion Mask
The wiki says emotions need the Emotion Mask worn, but gives no item number. A `Game:Special:Kinds` entry with the effect `EmotionMask` names the items;
then every emotion asks for one. No such entry (the default): no mask is asked. The wiki frees the wedding map from the mask; there is no wedding map yet.
