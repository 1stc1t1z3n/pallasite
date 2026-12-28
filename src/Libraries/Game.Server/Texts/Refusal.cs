using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The default texts of <see cref="Pallasite.Game.World.Entities.Reason"/>: a module with a wording of its own passes it instead</summary>
    public static class Refusal
    {
        public static readonly Text Dead = new("refusal.dead",
            "Não podes fazer isso enquanto estás morto.", "You cannot do that while you are dead.");

        public static readonly Text Match = new("refusal.match",
            "Não podes fazer isso durante um combate de arena.", "You cannot do that during an arena match.");

        public static readonly Text Copy = new("refusal.copy",
            "Não podes fazer isso dentro de uma dungeon ou a caminho de uma.", "You cannot do that inside a dungeon or on the way to one.");

        public static readonly Text Hidden = new("refusal.hidden",
            "Não podes fazer isso enquanto estás escondido.", "You cannot do that while you are hidden.");

        public static readonly Text Duel = new("refusal.duel",
            "Não podes fazer isso durante um duelo.", "You cannot do that during a duel.");

        public static readonly Text Fight = new("refusal.fight",
            "Não podes fazer isso logo depois de um combate.", "You cannot do that right after a fight.");

        public static readonly Text War = new("refusal.war",
            "Não podes fazer isso durante uma guerra de Guilds.", "You cannot do that during a guild war.");

        public static readonly Text Trade = new("refusal.trade",
            "Acaba primeiro a troca.", "Finish the trade first.");

        public static readonly Text Window = new("refusal.window",
            "Fecha primeiro a outra janela.", "Close the other window first.");

        public static readonly Text TooFar = new("refusal.too-far",
            "Estás demasiado longe.", "You are too far away.");

        public static readonly Text Pending = new("refusal.pending",
            "O pedido anterior ainda não acabou.", "The previous request has not finished yet.");
    }
}
