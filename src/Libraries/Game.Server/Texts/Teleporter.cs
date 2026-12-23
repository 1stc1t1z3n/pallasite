using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The NPCs who take a player to another map (teleporters/*.json)</summary>
    public static class Teleporter
    {
        public static readonly Text EventName = new("teleporter.event-name", "Viajar", "Travel");

        public static readonly Text Hello = new("teleporter.hello", "Para onde queres ir?", "Where do you want to go?");

        public static readonly Text Nothing = new("teleporter.nothing",
            "Não tenho nenhum destino para ti, por agora.",
            "I have no destination for you right now.");

        public static readonly Text OtherKingdom = new("teleporter.other-kingdom",
            "Eu só levo gente do meu reino.",
            "I only take people of my own kingdom.");

        public static readonly Text Choice = new("teleporter.choice", "{0} ({1} yang)", "{0} ({1} yang)");

        public static readonly Text ChoiceLevel = new("teleporter.choice-level", "{0} (nível {1})", "{0} (level {1})");

        public static readonly Text ChoiceFree = new("teleporter.choice-free", "{0} (grátis)", "{0} (free)");

        public static readonly Text More = new("teleporter.more", "Mais...", "More...");

        public static readonly Text PriceChanged = new("teleporter.price-changed",
            "O preço mudou com o teu nível e não te cobrei nada. Escolhe outra vez.",
            "The price changed with your level and you were charged nothing. Choose again.");

        public static readonly Text NotNow = new("teleporter.not-now", "Esse destino não está disponível agora.", "That destination is not available now.");

        public static readonly Text Close = new("teleporter.close", "Fica para outra vez", "Not now");

        public static readonly Text TooFar = new("teleporter.too-far", "Estás longe de mais de quem te leva.", "You are too far from the one who takes you.");

        public static readonly Text NoLevel = new("teleporter.no-level", "Precisas do nível {0} para ir para lá.", "You need level {0} to go there.");

        public static readonly Text NoYang = new("teleporter.no-yang", "Precisas de {0} yang para ir para lá.", "You need {0} yang to go there.");
    }
}
