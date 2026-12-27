using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Logging in and travelling between maps (the login itself answers with the client's status codes)</summary>
    public static class Travel
    {
        public static readonly Text CannotTravel = new("travel.cannot-travel",
            "Não é possível viajar para esse local neste momento.",
            "You cannot travel there right now.");

        public static readonly Text MapClosed = new("travel.map-closed", "Este mapa ainda não abriu.", "This map is not open yet.");

        public static readonly Text NoTownHere = new("travel.no-town-here",
            "Não há nenhuma cidade do teu reino neste mapa.",
            "There is no town of your kingdom on this map.");

        public static readonly Text CloseWindow = new("travel.close-window",
            "Fecha primeiro a janela que tens aberta.",
            "Close the window you have open first.");

        public static readonly Text Busy = new("travel.busy",
            "O pedido anterior ainda não acabou.",
            "The previous request has not finished yet.");

        public static readonly Text TooSoon = new("travel.too-soon",
            "Acabaste de chegar. Espera {0} segundos antes de viajar.",
            "You have just arrived. Wait {0} seconds before you travel.");

        public static readonly Text InADuel = new("travel.in-a-duel",
            "Não podes viajar durante um duelo.",
            "You cannot travel during a duel.");

        public static readonly Text InAWar = new("travel.in-a-war",
            "Não podes viajar com inimigos da guerra de Guilds à vista.",
            "You cannot travel with enemies of the guild war in sight.");

        public static readonly Text InAFight = new("travel.in-a-fight",
            "Não podes viajar em combate. Espera {0} segundos.",
            "You cannot travel during a fight. Wait {0} seconds.");

        public static readonly Text OtherKingdom = new("travel.other-kingdom",
            "Este portal é de outro reino.",
            "This portal belongs to another kingdom.");

        public static readonly Text Level = new("travel.level",
            "Precisas do nível {0} para viajar para esse mapa.",
            "You need level {0} to travel to that map.");
    }
}
