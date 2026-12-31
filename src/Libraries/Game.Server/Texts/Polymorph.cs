using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The polymorph balls (docs/design/characters/polymorph.md)</summary>
    public static class Polymorph
    {
        public static readonly Text NoMonster = new("polymorph.no-monster", "Esta bola não tem nenhum monstro.", "This ball holds no monster.");

        public static readonly Text NoBoss = new("polymorph.no-boss", "Não te podes transformar num chefe.", "You cannot turn into a boss.");

        public static readonly Text TooStrong = new("polymorph.too-strong", "Ainda não tens nível para te transformares neste monstro.", "You are not high enough a level to become this monster.");

        public static readonly Text AlreadyIn = new("polymorph.already-in", "Já estás transformado.", "You are already transformed.");

        public static readonly Text NotNow = new("polymorph.not-now", "Não podes fazer isso transformado.", "You cannot do that while transformed.");

        public static readonly Text NotHere = new("polymorph.not-here", "Não te podes transformar aqui.", "You cannot transform here.");

        public static readonly Text Ended = new("polymorph.ended", "Voltaste à tua forma.", "You are yourself again.");
    }
}
