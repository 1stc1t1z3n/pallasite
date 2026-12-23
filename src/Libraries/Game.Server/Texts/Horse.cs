using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The horse (docs/design/horse.md)</summary>
    public static class Horse
    {
        public static readonly Text None = new("horse.none", "Ainda não tens um cavalo.", "You do not have a horse yet.");

        public static readonly Text CannotMount = new("horse.cannot-mount", "Não podes montar agora.", "You cannot mount now.");

        public static readonly Text Dead = new("horse.dead", "O teu cavalo morreu.", "Your horse is dead.");

        public static readonly Text Tired = new("horse.tired", "O teu cavalo está cansado.", "Your horse is tired.");

        public static readonly Text TooSoon = new("horse.too-soon", "Espera um momento.", "Wait a moment.");

        public static readonly Text Threw = new("horse.threw", "O cavalo está exausto e atirou-te ao chão.", "The horse is exhausted and threw you off.");

        public static readonly Text NotInTheSaddle = new("horse.not-in-the-saddle", "Não podes fazer isso a cavalo.", "You cannot do that on horseback.");

        public static readonly Text Died = new("horse.died", "O teu cavalo morreu de cansaço.", "Your horse died of exhaustion.");

        public static readonly Text NotHere = new("horse.not-here", "Não podes montar numa masmorra nem num combate de arena.", "You cannot ride in a dungeon or an arena match.");

        public static readonly Text AfterPvp = new("horse.after-pvp", "Não podes montar logo depois de um combate contra jogadores.", "You cannot mount right after fighting players.");

        public static readonly Text Given = new("horse.given", "Cavalo de nível {0}.", "Horse of level {0}.");

        public static readonly Text BadLevel = new("horse.bad-level", "O nível do cavalo vai de 0 a {0}.", "The level of the horse goes from 0 to {0}.");

        public static readonly Text Taken = new("horse.taken", "O cavalo foi retirado.", "The horse was taken away.");
    }
}
