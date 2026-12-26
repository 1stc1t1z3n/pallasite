using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Marriage (docs/design/marriage.md): the Old Lady and the engagement</summary>
    public static class Marriage
    {
        public static readonly Text Closed = new("marriage.closed",
            "Por agora não há noivados.",
            "There are no engagements for now.");

        public static readonly Text Hello = new("marriage.hello",
            "Queres noivar? Os dois têm de estar aqui, com o anel de noivado.",
            "Do you want to get engaged? Both of you must be here, with the engagement ring.");

        public static readonly Text ChoiceEngage = new("marriage.choice-engage", "Quero noivar", "I want to get engaged");

        public static readonly Text ChoiceClose = new("marriage.choice-close", "Fechar", "Close");

        public static readonly Text AskName = new("marriage.ask-name",
            "Escreve o nome de quem queres que seja o teu par.",
            "Type the name of the one you want as your partner.");

        public static readonly Text NoSuchPlayer = new("marriage.no-such-player",
            "{0} não está aqui.",
            "{0} is not here.");

        public static readonly Text Waiting = new("marriage.waiting",
            "Já perguntei a {0}. Espera um momento.",
            "I asked {0}. Wait a moment.");

        public static readonly Text Question = new("marriage.question",
            "{0} quer noivar contigo. Aceitas?",
            "{0} wants to get engaged to you. Do you accept?");

        public static readonly Text Yes = new("marriage.yes", "Sim", "Yes");

        public static readonly Text No = new("marriage.no", "Não", "No");

        public static readonly Text PartnerSaidNo = new("marriage.partner-said-no",
            "{0} não aceitou.",
            "{0} did not accept.");

        public static readonly Text ServedAlready = new("marriage.served-already",
            "Só atendo um par de cada vez. Volta daqui a pouco.",
            "I serve one couple at a time. Come back in a moment.");

        public static readonly Text SameCharacter = new("marriage.same-character",
            "Precisas de outra pessoa.",
            "You need somebody else.");

        public static readonly Text NotHere = new("marriage.not-here", "{0} não está aqui.", "{0} is not here.");

        public static readonly Text Dead = new("marriage.dead", "{0} está morto.", "{0} is dead.");

        public static readonly Text Busy = new("marriage.busy", "{0} está ocupado.", "{0} is busy.");

        public static readonly Text TooFar = new("marriage.too-far", "{0} está longe de mais.", "{0} is too far.");

        public static readonly Text Level = new("marriage.level", "{0} precisa do nível {1}.", "{0} needs level {1}.");

        public static readonly Text LevelGap = new("marriage.level-gap",
            "Só noivam pares com até {0} níveis de diferença.",
            "Only couples up to {0} levels apart can get engaged.");

        public static readonly Text Kingdom = new("marriage.kingdom",
            "Têm de ser do mesmo reino.",
            "You must be of the same kingdom.");

        public static readonly Text Sex = new("marriage.sex",
            "Só noivam pares de sexos diferentes.",
            "Only couples of different sexes can get engaged.");

        public static readonly Text AlreadyPaired = new("marriage.already-paired",
            "{0} já tem noivo ou cônjuge.",
            "{0} is already engaged or married.");

        public static readonly Text ChangingKingdom = new("marriage.changing-kingdom",
            "{0} está a mudar de reino.",
            "{0} is changing kingdom.");

        public static readonly Text NoRing = new("marriage.no-ring", "{0} não tem o anel de noivado.", "{0} has no engagement ring.");

        public static readonly Text NoOutfit = new("marriage.no-outfit", "{0} não veste o traje.", "{0} is not wearing the outfit.");

        public static readonly Text NoYang = new("marriage.no-yang", "Faltam {0} yang a {1}.", "{1} needs {0} yang.");

        public static readonly Text NoSpace = new("marriage.no-space",
            "{0} não tem espaço na mochila para o anel.",
            "{0} has no room in the bag for the ring.");

        public static readonly Text Engaged = new("marriage.engaged",
            "Estás noivo de {0}. Parabéns!",
            "You are engaged to {0}. Congratulations!");

        public static readonly Text NotDone = new("marriage.not-done",
            "Não foi possível noivar agora. Nada foi gasto.",
            "The engagement could not be made now. Nothing was spent.");
    }
}
