using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The Alchemist and the energy crystal (docs/design/items/alchemist.md)</summary>
    public static class Crystal
    {
        public static readonly Text Label = new("crystal.label", "Cristal de energia", "Energy crystal");

        public static readonly Text Offer = new("crystal.offer",
            "Por {0} fragmentos de energia e {1} yang faço-te um cristal.", "For {0} energy fragments and {1} yang I will make you a crystal.");

        public static readonly Text FirstSure = new("crystal.first-sure",
            "O primeiro sai sempre bem.", "The first one always comes out right.");

        public static readonly Text MayFail = new("crystal.may-fail",
            "Pode falhar, e então perdes os fragmentos e o yang.", "It may fail, and then the fragments and the yang are lost.");

        public static readonly Text Yes = new("crystal.yes", "Fazer o cristal", "Make the crystal");

        public static readonly Text Made = new("crystal.made",
            "Aqui tens: um cristal de {0}%.", "Here you are: a crystal of {0}%.");

        public static readonly Text Failed = new("crystal.failed",
            "O cristal desfez-se. Perderam-se os fragmentos e o yang.", "The crystal broke apart. The fragments and the yang are lost.");

        public static readonly Text NotEnough = new("crystal.not-enough",
            "Precisas de {0} fragmentos de energia e {1} yang.", "You need {0} energy fragments and {1} yang.");

        public static readonly Text NoRoom = new("crystal.no-room",
            "Não tens espaço para o cristal.", "You have no room for the crystal.");
    }
}
