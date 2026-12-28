using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Parties; {0} is a player's name</summary>
    public static class Party
    {
        /// <summary>{0} is the minutes without taking part</summary>
        public static readonly Text NotTakingPart = new("party.not-taking-part",
            "<Grupo> Não participas há {0} minutos: não recebes experiência do grupo. Luta, cura ou abençoa para voltares a receber.",
            "<Party> You have not taken part for {0} minutes: you get no experience from the party. Fight, heal or bless to receive it again.");

        public static readonly Text RequestSent = new("party.request-sent",
            "<Grupo> Pediste para entrar no grupo de {0}.",
            "<Party> You asked to join {0}'s party.");

        public static readonly Text RequestAsks = new("party.request-asks",
            "<Grupo> {0} pede para entrar no teu grupo.",
            "<Party> {0} asks to join your party.");

        public static readonly Text RequestPending = new("party.request-pending",
            "<Grupo> Já tens um pedido à espera de resposta.",
            "<Party> You already have a request waiting for an answer.");

        public static readonly Text RequestTooMany = new("party.request-too-many",
            "<Grupo> {0} já tem demasiados pedidos à espera.",
            "<Party> {0} already has too many requests waiting.");

        public static readonly Text RequestWait = new("party.request-wait",
            "<Grupo> Espera um pouco antes de voltar a pedir a {0}.",
            "<Party> Wait a little before asking {0} again.");

        public static readonly Text RequestNoParty = new("party.request-no-party",
            "<Grupo> {0} não está num grupo.",
            "<Party> {0} is not in a party.");

        public static readonly Text RequestYouInParty = new("party.request-you-in-party",
            "<Grupo> Já estás num grupo.",
            "<Party> You are already in a party.");

        public static readonly Text RequestNotHere = new("party.request-not-here",
            "<Grupo> Não podes pedir para entrar num grupo aqui.",
            "<Party> You cannot ask to join a party here.");

        public static readonly Text RequestLevelGap = new("party.request-level-gap",
            "<Grupo> Entre ti e o líder há mais de 30 níveis.",
            "<Party> You are more than 30 levels apart from the leader.");

        public static readonly Text RequestLeaderInDungeon = new("party.request-leader-in-dungeon",
            "<Grupo> O líder do grupo está numa dungeon.",
            "<Party> The party's leader is in a dungeon.");

        public static readonly Text RequestLeaderAway = new("party.request-leader-away",
            "<Grupo> O líder do grupo não está disponível.",
            "<Party> The party's leader is not available.");

        public static readonly Text RequestDenied = new("party.request-denied",
            "<Grupo> {0} recusou o teu pedido.",
            "<Party> {0} refused your request.");

        public static readonly Text RequestNoAnswer = new("party.request-no-answer",
            "<Grupo> {0} não respondeu ao teu pedido.",
            "<Party> {0} did not answer your request.");

        public static readonly Text NotInParty = new("party.not-in-party",
            "<Grupo> Não estás num grupo.",
            "<Party> You are not in a party.");

        public static readonly Text NotFound = new("party.not-found",
            "<Grupo> Jogador não encontrado.",
            "<Party> Player not found.");

        public static readonly Text LeaderInvitesOnly = new("party.leader-invites-only",
            "<Grupo> Só o líder pode convidar membros para o grupo.",
            "<Party> Only the leader can invite members to the party.");

        public static readonly Text DifferentEmpire = new("party.different-empire",
            "<Grupo> Não podes formar um grupo com jogadores de outro reino.",
            "<Party> You cannot form a party with players of another empire.");

        public static readonly Text LevelGap = new("party.level-gap",
            "<Grupo> Só podes convidar jogadores até 30 níveis acima ou abaixo do teu.",
            "<Party> You can only invite players up to 30 levels above or below yours.");

        public static readonly Text AlreadyInParty = new("party.already-in-party",
            "<Grupo> {0} já está num grupo.",
            "<Party> {0} is already in a party.");

        public static readonly Text Full = new("party.full",
            "<Grupo> Não podes convidar mais membros para o grupo.",
            "<Party> You cannot invite more members to the party.");

        public static readonly Text Disbanded = new("party.disbanded",
            "<Grupo> O grupo foi desfeito.",
            "<Party> The party was disbanded.");

        public static readonly Text NoAnswer = new("party.no-answer",
            "<Grupo> {0} não respondeu ao convite para o grupo.",
            "<Party> {0} did not answer the party invitation.");

        public static readonly Text BlocksInvites = new("party.blocks-invites",
            "<Grupo> {0} não aceita convites para grupos.",
            "<Party> {0} does not accept party invitations.");

        public static readonly Text Declined = new("party.declined",
            "<Grupo> {0} recusou o convite para o grupo.",
            "<Party> {0} declined the party invitation.");

        public static readonly Text InviterGone = new("party.inviter-gone",
            "<Grupo> Não foi possível encontrar quem te convidou.",
            "<Party> The player who invited you could not be found.");

        public static readonly Text FullCannotJoin = new("party.full-cannot-join",
            "<Grupo> O grupo está cheio, não te podes juntar.",
            "<Party> The party is full, you cannot join.");

        public static readonly Text CannotAccept = new("party.cannot-accept",
            "<Grupo> Não podes aceitar o convite para o grupo.",
            "<Party> You cannot accept the party invitation.");

        public static readonly Text Joined = new("party.joined",
            "<Grupo> {0} entrou no grupo.",
            "<Party> {0} joined the party.");

        public static readonly Text YouJoined = new("party.you-joined",
            "<Grupo> Entraste no grupo de {0}.",
            "<Party> You joined {0}'s party.");

        public static readonly Text InDungeonLeave = new("party.dungeon-leave",
            "<Grupo> Não podes sair do grupo dentro de uma dungeon.",
            "<Party> You cannot leave the party inside a dungeon.");

        public static readonly Text InDungeonKick = new("party.dungeon-kick",
            "<Grupo> Não podes expulsar um membro enquanto tu ou ele estão numa dungeon.",
            "<Party> You cannot remove a member while you or he is inside a dungeon.");

        public static readonly Text InDungeonDisband = new("party.dungeon-disband",
            "<Grupo> Não podes desfazer o grupo enquanto tu ou um membro estão numa dungeon.",
            "<Party> You cannot end the party while you or a member is inside a dungeon.");

        public static readonly Text LeaderKicksOnly = new("party.leader-kicks-only",
            "<Grupo> Só o líder pode expulsar membros do grupo.",
            "<Party> Only the leader can kick members from the party.");

        public static readonly Text YouLeft = new("party.you-left",
            "<Grupo> Saíste do grupo.",
            "<Party> You left the party.");

        public static readonly Text YouWereKicked = new("party.you-were-kicked",
            "<Grupo> Foste expulso do grupo.",
            "<Party> You were kicked from the party.");
    }
}
