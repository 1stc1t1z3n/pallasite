using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The party finder's lines of chat; {0} is the target, {1} the leader's name</summary>
    public static class PartyFinder
    {
        public static readonly Text Listed = new("party-finder.listed",
            "<Procura de grupo> O grupo de {1} procura gente para {0}.",
            "<Party finder> The party of {1} looks for people for {0}.");

        public static readonly Text Ended = new("party-finder.ended",
            "<Procura de grupo> O grupo deixou de procurar gente para {0}.",
            "<Party finder> The party no longer looks for people for {0}.");
    }
}
