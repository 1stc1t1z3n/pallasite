using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The fixed pages of the server's own quests (the soul stone, the sash NPC); quest files bring their own</summary>
    public static class Quests
    {
        // the buttons of the server's own talks, seen when one person has several
        public static readonly Text MarriageButton = new("quests.marriage-button", "Casamento", "Marriage");

        public static readonly Text QuizButton = new("quests.quiz-button", "Concurso", "Quiz");

        public static readonly Text GuildButton = new("quests.guild-button", "Guild", "Guild");

        public static readonly Text SashButton = new("quests.sash-button", "Faixas", "Sashes");

        public static readonly Text KingdomWarButton = new("quests.kingdom-war-button", "Guerra dos reinos", "Kingdom war");

        public static readonly Text Accept = new("quests.accept",
            "Aceitar",
            "Accept");

        public static readonly Text NotNow = new("quests.not-now",
            "Agora não",
            "Not now");

        public static readonly Text HandOverAsk = new("quests.hand-over-ask",
            "Trazes o que te pedi. Queres entregar-mo?",
            "You have what I asked for. Will you hand it over?");

        public static readonly Text HandOverLine = new("quests.hand-over-line",
            "{0}: {1}",
            "{0}: {1}");

        public static readonly Text HandOverYes = new("quests.hand-over-yes",
            "Entregar",
            "Hand it over");

        public static readonly Text Declined = new("quests.declined",
            "Volta quando quiseres.",
            "Come back whenever you like.");

        public static readonly Text NoLongerOffered = new("quests.no-longer-offered",
            "Isto já não está disponível para ti.",
            "This is no longer available to you.");

        public static readonly Text AlreadyBegun = new("quests.already-begun",
            "Já tens esta missão. Acaba-a primeiro.",
            "You have this quest already. Finish it first.");

        public static readonly Text NotForYou = new("quests.not-for-you",
            "Ainda não podes usar isto.",
            "You cannot use this yet.");

        public static readonly Text SeasonOver = new("quests.season-over",
            "O tempo desta missão acabou: {0}. O que juntaste continua contigo.",
            "The time of this quest is over: {0}. What you gathered stays with you.");

        public static readonly Text Full = new("quests.full",
            "Não tens espaço para o que te quero dar.",
            "You have no room for what I want to give you.");

        public static readonly Text Busy = new("quests.busy",
            "Acaba o que estás a fazer e fala comigo de novo.",
            "Finish what you are doing and talk to me again.");

        public static readonly Text Missing = new("quests.missing",
            "Não tens contigo o que é preciso.",
            "You do not have what is needed with you.");

        public static readonly Text Close = new("quests.close",
            "Fechar",
            "Close");

        public static readonly Text Cancel = new("quests.cancel",
            "Cancelar",
            "Cancel");

        public static readonly Text MenuGreeting = new("quests.menu-greeting",
            "Em que te posso ajudar?",
            "How can I help you?");

        public static readonly Text StorekeeperIntro = new("quests.storekeeper-intro",
            "Guardo o que não podes levar, para todas as personagens da tua conta.",
            "I keep what you cannot carry, for every character of your account.");

        public static readonly Text StorekeeperOpen = new("quests.storekeeper-open",
            "Abrir o armazém",
            "Open the storage");

        public static readonly Text SashIntro = new("quests.sash-intro",
            "Posso juntar duas faixas do mesmo grau numa melhor,",
            "I can combine two sashes of the same grade into a better one,");

        public static readonly Text SashIntroAbsorb = new("quests.sash-intro-absorb",
            "ou fazer uma faixa absorver os bónus de uma arma ou de uma armadura.",
            "or have a sash absorb the bonuses of a weapon or a body armour.");

        public static readonly Text SashCombine = new("quests.sash-combine",
            "Juntar faixas",
            "Combine sashes");

        public static readonly Text SashAbsorb = new("quests.sash-absorb",
            "Absorver bónus",
            "Absorb bonuses");
    }
}
