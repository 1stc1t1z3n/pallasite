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

        public static readonly Text Trade = new("refusal.trade",
            "Acaba primeiro a troca.", "Finish the trade first.");

        public static readonly Text Window = new("refusal.window",
            "Fecha primeiro a outra janela.", "Close the other window first.");

        public static readonly Text Pending = new("refusal.pending",
            "O pedido anterior ainda não acabou.", "The previous request has not finished yet.");
    }
}
