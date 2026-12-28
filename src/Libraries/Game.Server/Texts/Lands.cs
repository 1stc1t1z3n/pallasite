using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Guild land (docs/design/guild-land.md)</summary>
    public static class Lands
    {
        public static readonly Text AgentButton = new("lands.agent-button", "Terreno", "Land");
        public static readonly Text Offer = new("lands.offer",
            "Este terreno custa {0} yang.\nSó o líder de uma Guild de nível {1} ou mais o pode comprar.",
            "This plot costs {0} yang.\nOnly the leader of a Guild of level {1} or higher can buy it.");
        public static readonly Text Buy = new("lands.buy", "Comprar", "Buy");
        public static readonly Text Cancel = new("lands.cancel", "Cancelar", "Cancel");
        public static readonly Text Bought = new("lands.bought", "[Guild] O terreno é da tua Guild.", "[Guild] The plot is your Guild's.");
        public static readonly Text Sold = new("lands.sold", "A Guild {0} comprou um terreno.", "The Guild {0} has bought a plot.");
        public static readonly Text NotLeader = new("lands.not-leader",
            "[Guild] Só o líder de uma Guild pode comprar um terreno.", "[Guild] Only the leader of a Guild can buy a plot.");
        public static readonly Text Level = new("lands.level",
            "[Guild] O nível da tua Guild não chega para este terreno.", "[Guild] Your Guild's level is too low for this plot.");
        public static readonly Text OnePlot = new("lands.one-plot", "[Guild] A tua Guild já tem um terreno.", "[Guild] Your Guild already has a plot.");
        public static readonly Text Taken = new("lands.taken", "[Guild] Este terreno já foi vendido.", "[Guild] This plot has been sold.");
        public static readonly Text NotEnoughYang = new("lands.not-enough-yang", "[Guild] Não tens yang suficiente.", "[Guild] You do not have enough yang.");
        public static readonly Text TooFar = new("lands.too-far", "[Guild] Estás demasiado longe.", "[Guild] You are too far away.");
        public static readonly Text TryAgain = new("lands.try-again", "[Guild] A compra não foi feita. Tenta outra vez.", "[Guild] The plot was not bought. Try again.");
    }
}
