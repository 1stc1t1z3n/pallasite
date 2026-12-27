using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The fixed pages of the server's own quests (the soul stone, the sash NPC); quest files bring their own</summary>
    public static class Quests
    {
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

        public static readonly Text SoulStoneNoSkillGroup = new("quests.soul-stone-no-skill-group",
            "Tens de escolher um caminho de habilidades antes de treinar com uma pedra da alma.",
            "You have to choose a skill path before training with a soul stone.");

        public static readonly Text SoulStoneNotReady = new("quests.soul-stone-not-ready",
            "A tua mente ainda não está preparada. Espera antes de voltares a treinar com uma pedra da alma.",
            "Your mind is not ready yet. Wait before training with a soul stone again.");

        public static readonly Text SoulStoneNothing = new("quests.soul-stone-nothing",
            "Nenhuma das tuas habilidades está em grão-mestre: não há nada para treinar.",
            "None of your skills is at grand master: there is nothing to train.");

        public static readonly Text SoulStoneWhich = new("quests.soul-stone-which",
            "Que habilidade queres treinar?",
            "Which skill do you want to train?");

        public static readonly Text SoulStoneAlignmentTooLow = new("quests.soul-stone-alignment-too-low",
            "O teu alinhamento é demasiado baixo para treinar esta habilidade.",
            "Your alignment is too low to train this skill.");

        public static readonly Text SoulStoneSkill = new("quests.soul-stone-skill",
            "{0}, grau {1}.",
            "{0}, grade {1}.");

        public static readonly Text SoulStoneCost = new("quests.soul-stone-cost",
            "Custa {0} de alinhamento se correr bem, menos se falhar.",
            "It costs {0} alignment if it works, less if it fails.");

        public static readonly Text SoulStoneDoubled = new("quests.soul-stone-doubled",
            "O teu alinhamento é negativo: o custo é a dobrar.",
            "Your alignment is negative: the cost is doubled.");

        public static readonly Text SoulStoneGoesNegative = new("quests.soul-stone-goes-negative",
            "O teu alinhamento é mais baixo do que o custo: vai ficar negativo.",
            "Your alignment is lower than the cost: it will go negative.");

        public static readonly Text SoulStoneUsedUp = new("quests.soul-stone-used-up",
            "A pedra da alma gasta-se, quer o treino corra bem quer não.",
            "The soul stone is used up, whether the training works or not.");

        public static readonly Text SoulStoneTrain = new("quests.soul-stone-train",
            "Treinar",
            "Train");

        public static readonly Text SoulStoneTypeWord = new("quests.soul-stone-type-word",
            "Escreve \"{0}\" para continuar.",
            "Type \"{0}\" to go on.");

        public static readonly Text SoulStoneCannotNow = new("quests.soul-stone-cannot-now",
            "Não podes treinar com esta pedra da alma agora.",
            "You cannot train with this soul stone now.");

        public static readonly Text SoulStonePerfect = new("quests.soul-stone-perfect",
            "{0} chegou a mestre perfeito.",
            "{0} has reached perfect master.");

        public static readonly Text SoulStoneWorked = new("quests.soul-stone-worked",
            "O treino correu bem: {0} está agora no grau {1}.",
            "The training worked: {0} is now grade {1}.");

        public static readonly Text SoulStoneFailed = new("quests.soul-stone-failed",
            "O treino falhou. A tua mente ainda não está preparada: tenta outra vez mais tarde.",
            "The training failed. Your mind is not ready yet: try again later.");
    }
}
