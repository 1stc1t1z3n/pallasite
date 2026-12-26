using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The roles of a party (CG-19); {0} is a player's name, {1} the name of a role in the language of the one who reads</summary>
    public static class PartyRole
    {
        /// <summary>The names of the roles 2 to 7 (the numbers of the party packets)</summary>
        private static readonly Text[] Names =
        [
            new("party.role-attacker", "atacante", "attacker"),
            new("party.role-tank", "guerreiro de lâmina", "blade fighter"),
            new("party.role-blocker", "bloqueador", "blocker"),
            new("party.role-skill-master", "mestre das perícias", "skill master"),
            new("party.role-berserker", "berserker", "berserker"),
            new("party.role-defender", "defensor", "defender"),
        ];

        /// <summary>The name of a role (2 to 7)</summary>
        public static Text NameOf(byte role) => Names[Math.Clamp(role - 2, 0, Names.Length - 1)];

        public static readonly Text Given = new("party.role-given",
            "<Grupo> {0} recebeu o papel de {1}.",
            "<Party> {0} was given the role of {1}.");

        public static readonly Text Taken = new("party.role-taken",
            "<Grupo> {0} deixou de ter o papel de {1}.",
            "<Party> {0} no longer has the role of {1}.");

        public static readonly Text Full = new("party.role-full",
            "<Grupo> O grupo já tem todos os {1} que a tua Liderança permite ({0}).",
            "<Party> The party already has all the {1} roles your Leadership allows ({0}).");

        public static readonly Text Locked = new("party.role-locked",
            "<Grupo> A tua Liderança ainda não abre o papel de {1}: precisa do nível {0}.",
            "<Party> Your Leadership does not open the role of {1} yet: it needs level {0}.");

        public static readonly Text HasRole = new("party.role-has-one",
            "<Grupo> {0} já tem o papel de {1}. Tira-o primeiro.",
            "<Party> {0} already has the role of {1}. Take it away first.");

        public static readonly Text TotalFull = new("party.role-total-full",
            "<Grupo> O grupo já tem todos os papéis que a tua Liderança permite ({0}).",
            "<Party> The party already has all the roles your Leadership allows ({0}).");

        public static readonly Text TooFast = new("party.role-too-fast",
            "<Grupo> Espera um segundo antes de mudar outro papel.",
            "<Party> Wait a second before changing another role.");

        public static readonly Text LeaderOnly = new("party.role-leader-only",
            "<Grupo> Só o líder dá e tira papéis.",
            "<Party> Only the leader gives and takes roles.");
    }

    /// <summary>The leader's call of a member (CG-19)</summary>
    public static class PartyCall
    {
        public static readonly Text NeedsLeadership = new("party.call-leadership",
            "<Grupo> Precisas de Liderança {0} para chamar um membro.",
            "<Party> You need Leadership {0} to call a member.");

        public static readonly Text LeaderOnly = new("party.call-leader-only",
            "<Grupo> Só o líder chama membros.",
            "<Party> Only the leader calls members.");

        public static readonly Text NotHere = new("party.call-not-here",
            "<Grupo> {0} não está no mesmo mapa e canal que tu.",
            "<Party> {0} is not on the same map and channel as you.");

        public static readonly Text Wait = new("party.call-wait",
            "<Grupo> Espera {0} s antes de chamar outra vez.",
            "<Party> Wait {0} s before calling again.");

        public static readonly Text Busy = new("party.call-busy",
            "<Grupo> Não podes chamar {0} agora: está numa luta, num duelo, numa guerra, na arena ou numa masmorra.",
            "<Party> You cannot call {0} now: in a fight, a duel, a war, an arena or a dungeon.");

        public static readonly Text YouBusy = new("party.call-you-busy",
            "<Grupo> Não podes chamar agora: estás numa luta, num duelo, numa guerra, na arena ou numa masmorra, ou estás morto.",
            "<Party> You cannot call now: you are in a fight, a duel, a war, an arena or a dungeon, or dead.");

        public static readonly Text NoPlace = new("party.call-no-place",
            "<Grupo> Não há onde {0} possa ficar ao teu lado.",
            "<Party> There is no place for {0} to stand beside you.");

        public static readonly Text Asked = new("party.call-asked",
            "<Grupo> Chamaste {0}. À espera da resposta.",
            "<Party> You called {0}. Waiting for the answer.");

        public static readonly Text Question = new("party.call-question",
            "{0} chama-te para junto dele.",
            "{0} calls you to his side.");

        public static readonly Text Yes = new("party.call-yes", "Ir", "Go");

        public static readonly Text No = new("party.call-no", "Ficar", "Stay");

        public static readonly Text Refused = new("party.call-refused",
            "<Grupo> {0} não aceitou a chamada.",
            "<Party> {0} did not accept the call.");

        public static readonly Text Done = new("party.call-done",
            "<Grupo> {0} foi ter contigo.",
            "<Party> {0} came to you.");
    }
}
