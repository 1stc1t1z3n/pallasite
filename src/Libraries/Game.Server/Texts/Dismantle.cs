using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The Alchemist and the old pieces (docs/design/items/alchemist.md)</summary>
    public static class Dismantle
    {
        public static readonly Text Ask = new("alchemist.ask",
            "Isto é {0}. Se o desfizer, perde-se para sempre.", "This is {0}. If I take it apart, it is gone for good.");

        public static readonly Text Ask2 = new("alchemist.ask-2",
            "Pode dar fragmentos, ou não sobrar nada.", "It may give fragments, or leave nothing.");

        /// <summary>Only when the piece holds stones</summary>
        public static readonly Text Stones = new("alchemist.stones",
            "As pedras dentro dela também se perdem.", "The stones in it are lost too.");

        public static readonly Text Yes = new("alchemist.yes", "Desfazer", "Take it apart");

        public static readonly Text No = new("alchemist.no", "Agora não", "Not now");

        public static readonly Text Got = new("alchemist.got",
            "Aqui tens: {0} fragmentos de energia.", "Here you are: {0} energy fragments.");

        public static readonly Text Failed = new("alchemist.failed",
            "Desfez-se em pó. Não sobrou nada.", "It fell to dust. Nothing is left.");

        public static readonly Text TooLow = new("alchemist.too-low",
            "Volta quando tiveres o nível {0}.", "Come back when you are level {0}.");

        public static readonly Text NotThis = new("alchemist.not-this",
            "Só aceito armas, armaduras e joias de nível {0} ou mais.", "I only take weapons, armour and jewellery of level {0} or more.");

        public static readonly Text Bound = new("alchemist.not-yours-to-give",
            "Essa peça está presa a ti. Não lhe posso tocar.", "That piece is bound to you. I cannot touch it.");

        public static readonly Text NoRoom = new("alchemist.no-room",
            "Não tens espaço para os fragmentos.", "You have no room for the fragments.");
    }
}
