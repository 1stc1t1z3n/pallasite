using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    public static class Emotes
    {
        public static readonly Text NeedsMask = new("emotes.needs-mask",
            "Precisas da Máscara de Emoções equipada.", "You need to wear the Emotion Mask.");

        public static readonly Text SameSex = new("emotes.same-sex",
            "Esse beijo só é possível entre um homem e uma mulher.", "That kiss is only possible between a man and a woman.");

        public static readonly Text TooFar = new("emotes.too-far",
            "Estás demasiado longe.", "You are too far away.");

        public static readonly Text OtherBusy = new("emotes.other-busy",
            "{0} não pode agora.", "{0} cannot do that now.");

        public static readonly Text Refuses = new("emotes.refuses",
            "{0} não aceita emoções.", "{0} takes no emotions.");

        public static readonly Text Wait = new("emotes.wait",
            "Espera {0} s antes de voltares a pedir a este jogador.", "Wait {0} s before asking this player again.");

        public static readonly Text Asked = new("emotes.asked",
            "Pedido enviado a {0}.", "You asked {0}.");

        public static readonly Text SaidNo = new("emotes.said-no",
            "{0} não aceitou.", "{0} did not accept.");

        public static readonly Text AskKiss = new("emotes.ask-kiss",
            "{0} quer dar-te um beijo.", "{0} wants to kiss you.");

        public static readonly Text AskFrenchKiss = new("emotes.ask-french-kiss",
            "{0} quer dar-te um beijo à francesa.", "{0} wants to french kiss you.");

        public static readonly Text AskSlap = new("emotes.ask-slap",
            "{0} quer dar-te uma bofetada.", "{0} wants to slap you.");

        public static readonly Text Yes = new("emotes.yes", "Aceitar", "Accept");

        public static readonly Text No = new("emotes.no", "Recusar", "Refuse");

        public static readonly Text NoMore = new("emotes.no-more", "Recusar todos", "Refuse everybody");

        public static readonly Text BlockOn = new("emotes.block-on",
            "Deixaste de aceitar emoções. /emotion_block off volta a aceitar.", "You take no more emotions. /emotion_block off takes them again.");

        public static readonly Text BlockOff = new("emotes.block-off",
            "Voltas a aceitar emoções.", "You take emotions again.");

        public static readonly Text YouAllow = new("emotes.you-allow",
            "Permites as emoções de {0}.", "You allow the emotions of {0}.");

        public static readonly Text AllowsYou = new("emotes.allows-you",
            "{0} permite as tuas emoções.", "{0} allows your emotions.");
    }
}
