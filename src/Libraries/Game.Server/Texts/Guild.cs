using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Guilds</summary>
    public static class Guild
    {
        public static readonly Text NotInGuild = new("guild.not-in-guild",
            "[Guilda] Não pertences a nenhuma guilda.",
            "[Guild] You are not in a guild.");

        public static readonly Text NotEnoughExperience = new("guild.not-enough-experience",
            "[Guilda] Não tens experiência suficiente.",
            "[Guild] You do not have enough experience.");

        public static readonly Text MaxLevel = new("guild.max-level",
            "[Guilda] A guilda já está no nível máximo.",
            "[Guild] The guild is already at the maximum level.");

        public static readonly Text PlayerNotFound = new("guild.player-not-found",
            "[Guilda] Esse jogador não foi encontrado.",
            "[Guild] That player was not found.");

        public static readonly Text CannotReceiveInvites = new("guild.cannot-receive-invites",
            "[Guilda] O outro jogador não pode receber convites neste momento.",
            "[Guild] That player cannot receive invitations right now.");

        public static readonly Text NoInvitePermission = new("guild.no-invite-permission",
            "[Guilda] Não tens permissão para convidar membros.",
            "[Guild] You are not allowed to invite members.");

        public static readonly Text OtherEmpire = new("guild.other-empire",
            "[Guilda] Não podes convidar jogadores de outro reino.",
            "[Guild] You cannot invite players of another empire.");

        public static readonly Text Full = new("guild.full",
            "[Guilda] A guilda já tem o número máximo de membros.",
            "[Guild] The guild already has the maximum number of members.");

        public static readonly Text LeftRecently = new("guild.left-recently",
            "[Guilda] Quem saiu de uma guilda há menos de {0} dia(s) não pode ser convidado.",
            "[Guild] A player who left a guild less than {0} day(s) ago cannot be invited.");

        public static readonly Text DisbandedRecently = new("guild.disbanded-recently",
            "[Guilda] Quem dissolveu uma guilda há menos de {0} dia(s) não pode ser convidado.",
            "[Guild] A player who disbanded a guild less than {0} day(s) ago cannot be invited.");

        public static readonly Text AlreadyInGuild = new("guild.already-in-guild",
            "[Guilda] O outro jogador já pertence a outra guilda.",
            "[Guild] That player is already in another guild.");

        public static readonly Text NoLeaderPermission = new("guild.no-leader-permission",
            "[Guilda] Não tens permissão para nomear um líder.",
            "[Guild] You are not allowed to appoint a leader.");

        public static readonly Text OwnerLeaderLocked = new("guild.owner-leader-locked",
            "[Guilda] Não podes alterar o estado de líder do dono da guilda.",
            "[Guild] You cannot change the leader status of the guild's owner.");

        public static readonly Text NotMember = new("guild.not-member",
            "[Guilda] Esse jogador não é membro da tua guilda.",
            "[Guild] That player is not a member of your guild.");

        public static readonly Text NoNewsPermission = new("guild.no-news-permission",
            "[Guilda] Não tens permissão para criar notícias da guilda.",
            "[Guild] You are not allowed to post guild news.");

        public static readonly Text NewsCannotDelete = new("guild.news-cannot-delete",
            "[Guilda] Esta mensagem não pode ser apagada.",
            "[Guild] This message cannot be deleted.");

        public static readonly Text NoRankPermission = new("guild.no-rank-permission",
            "[Guilda] Não tens permissão para alterar um cargo.",
            "[Guild] You are not allowed to change a rank.");

        public static readonly Text LeaderRankLocked = new("guild.leader-rank-locked",
            "[Guilda] Não podes alterar as permissões do líder da guilda.",
            "[Guild] You cannot change the permissions of the guild leader.");

        public static readonly Text NoRenamePermission = new("guild.no-rename-permission",
            "[Guilda] Não tens permissão para mudar o nome de um cargo.",
            "[Guild] You are not allowed to rename a rank.");

        public static readonly Text LeaderRankNameLocked = new("guild.leader-rank-name-locked",
            "[Guilda] Não podes mudar o nome do cargo de líder da guilda.",
            "[Guild] You cannot rename the guild leader's rank.");

        public static readonly Text InvalidName = new("guild.invalid-name",
            "[Guilda] O nome da guilda tem de ter de 2 a 12 letras ou algarismos.",
            "[Guild] The guild name must have 2 to 12 letters or digits.");

        public static readonly Text CreateAfterDisband = new("guild.create-after-disband",
            "[Guilda] Depois de dissolveres uma guilda, não podes criar outra durante {0} dia(s).",
            "[Guild] After disbanding a guild, you cannot create a new one for {0} day(s).");

        public static readonly Text CreateAfterLeave = new("guild.create-after-leave",
            "[Guilda] Depois de saíres de uma guilda, não podes criar outra durante {0} dia(s).",
            "[Guild] After leaving a guild, you cannot create a new one for {0} day(s).");

        public static readonly Text NameInUse = new("guild.name-in-use",
            "[Guilda] Esse nome de guilda já está a ser usado.",
            "[Guild] That guild name is already in use.");

        public static readonly Text AlreadyInAGuild = new("guild.already-in-a-guild",
            "[Guilda] Já pertences a uma guilda.",
            "[Guild] You are already in a guild.");

        public static readonly Text NotFound = new("guild.not-found",
            "[Guilda] A guilda não foi encontrada.",
            "[Guild] The guild was not found.");

        public static readonly Text OwnerCannotLeave = new("guild.owner-cannot-leave",
            "[Guilda] O dono não pode sair da guilda: tem de a dissolver ou passar a outro membro.",
            "[Guild] The owner cannot leave the guild: disband it or hand it over to another member first.");

        public static readonly Text ManagerHello = new("guild.manager.hello",
            "Sou o responsável pelas guildas desta aldeia.\nFundar uma guilda exige nível {0} e {1} Yang.",
            "I look after the guilds of this village.\nFounding a guild takes level {0} and {1} Yang.");

        public static readonly Text ChoiceFound = new("guild.choice.found", "Fundar uma guilda", "Found a guild");

        public static readonly Text ChoiceDisband = new("guild.choice.disband", "Dissolver a minha guilda", "Disband my guild");

        public static readonly Text ChoiceClose = new("guild.choice.close", "Fechar", "Close");

        public static readonly Text ChoiceContinue = new("guild.choice.continue", "Continuar", "Continue");

        public static readonly Text ChoiceCancel = new("guild.choice.cancel", "Cancelar", "Cancel");

        public static readonly Text ChoiceDisbandYes = new("guild.choice.disband-yes", "Dissolver", "Disband");

        public static readonly Text FoundAsk = new("guild.found.ask",
            "Vais pagar {0} Yang.\nA seguir, escolhe o nome da guilda na janela que se abre.",
            "You will pay {0} Yang.\nNext, choose the guild's name in the window that opens.");

        public static readonly Text FoundInGuild = new("guild.found.in-guild",
            "Já pertences a uma guilda.", "You are in a guild already.");

        public static readonly Text FoundLevel = new("guild.found.level",
            "Precisas de nível {0} para fundar uma guilda.", "You need level {0} to found a guild.");

        public static readonly Text FoundGold = new("guild.found.gold",
            "Precisas de {0} Yang para fundar uma guilda.", "You need {0} Yang to found a guild.");

        public static readonly Text FoundWithdrawn = new("guild.found.withdrawn",
            "[Guilda] Quem saiu de uma guilda não pode fundar outra durante {0} dia(s).",
            "[Guild] After leaving a guild you cannot found one for {0} day(s).");

        public static readonly Text FoundDisbanded = new("guild.found.disbanded",
            "[Guilda] Quem dissolveu uma guilda não pode fundar outra durante {0} dia(s).",
            "[Guild] After disbanding a guild you cannot found one for {0} day(s).");

        public static readonly Text FoundNameInvalid = new("guild.found.name-invalid",
            "[Guilda] O nome deve ter entre {0} e {1} letras ou algarismos, sem acentos nem espaços.",
            "[Guild] The name must have {0} to {1} letters or digits, with no accents or spaces.");

        public static readonly Text FoundNameTaken = new("guild.found.name-taken",
            "[Guilda] Já existe uma guilda com esse nome.", "[Guild] A guild with that name exists already.");

        public static readonly Text FoundFailed = new("guild.found.failed",
            "[Guilda] Não foi possível fundar a guilda. Não pagaste nada.",
            "[Guild] The guild could not be founded. You paid nothing.");

        public static readonly Text Founded = new("guild.found.done",
            "[Guilda] A guilda {0} foi fundada. És o líder.", "[Guild] The guild {0} was founded. You are its leader.");

        public static readonly Text DisbandNotLeader = new("guild.disband.not-leader",
            "Só o líder pode dissolver a guilda.", "Only the leader can disband the guild.");

        public static readonly Text DisbandNoGuild = new("guild.disband.no-guild",
            "Não pertences a nenhuma guilda.", "You are not in a guild.");

        public static readonly Text DisbandAsk = new("guild.disband.ask",
            "Dissolver a guilda {0}?\nOs membros saem e ninguém pode fundar ou entrar noutra guilda durante {1} dia(s).",
            "Disband the guild {0}?\nThe members leave and nobody can found or join a guild for {1} day(s).");

        public static readonly Text Disbanded = new("guild.disband.done",
            "[Guilda] A guilda {0} foi dissolvida.", "[Guild] The guild {0} was disbanded.");

        public static readonly Text FoundBusy = new("guild.found.busy",
            "[Guilda] Não podes fundar uma guilda durante uma troca ou numa loja.",
            "[Guild] You cannot found a guild during a trade or in a shop.");

        public static readonly Text NoLongerMember = new("guild.no-longer-member",
            "Já não pertences a essa guilda.",
            "You are no longer in that guild.");

        public static readonly Text Left = new("guild.left",
            "[Guilda] Saíste da guilda {0}. Aguarda {1} dia(s) antes de entrares noutra ou fundares uma.",
            "[Guild] You left the guild {0}. Wait {1} day(s) before joining another or founding one.");

        /// <summary>The names of the ranks of a new guild, in the language of its founder (the packet takes 8 characters)</summary>
        public static readonly Text RankLeader = new("guild.rank.leader", "Líder", "Leader");

        public static readonly Text RankMember = new("guild.rank.member", "Membro", "Member");

        public static readonly Text LeaveOwner = new("guild.leave.owner",
            "[Guilda] O dono da guilda não pode sair: dissolve a guilda.",
            "[Guild] The owner of the guild cannot leave: disband the guild.");

        public static readonly Text LeaveAtWar = new("guild.leave.at-war",
            "[Guilda] Não podes sair da guilda enquanto ela está em guerra.",
            "[Guild] You cannot leave the guild while it is at war.");

        public static readonly Text ExpelNoRight = new("guild.expel.no-right",
            "[Guilda] O teu cargo não pode expulsar membros.",
            "[Guild] Your rank cannot expel members.");

        public static readonly Text ExpelNotMember = new("guild.expel.not-member",
            "[Guilda] Esse jogador não é membro da tua guilda.",
            "[Guild] That player is not a member of your guild.");

        public static readonly Text ExpelOwner = new("guild.expel.owner",
            "[Guilda] O dono da guilda não pode ser expulso.",
            "[Guild] The owner of the guild cannot be expelled.");

        public static readonly Text ExpelSelf = new("guild.expel.self",
            "[Guilda] Para saíres da guilda usa o comando de sair.",
            "[Guild] To leave the guild use the leave command.");

        public static readonly Text ExpelAtWar = new("guild.expel.at-war",
            "[Guilda] Não podes expulsar membros enquanto a guilda está em guerra.",
            "[Guild] You cannot expel members while the guild is at war.");

        public static readonly Text ExpelDone = new("guild.expel.done",
            "[Guilda] {0} foi expulso da guilda.",
            "[Guild] {0} was expelled from the guild.");

        public static readonly Text Expelled = new("guild.expelled",
            "[Guilda] Foste expulso da guilda {0}. Aguarda {1} dia(s) antes de entrares noutra ou fundares uma.",
            "[Guild] You were expelled from the guild {0}. Wait {1} day(s) before joining another or founding one.");

        public static readonly Text TooFast = new("guild.too-fast",
            "[Guilda] Aguarda um momento antes do próximo comando da guilda.",
            "[Guild] Wait a moment before the next guild command.");

        public static readonly Text ExpelAbove = new("guild.expel.above",
            "[Guilda] Não podes expulsar quem tem o teu cargo ou acima.",
            "[Guild] You cannot expel a member of your own rank or above.");

        public static readonly Text GradeNoRight = new("guild.grade.no-right",
            "[Guilda] Só o dono e os líderes da guilda mudam o cargo dos membros.",
            "[Guild] Only the owner and the leaders of the guild change the rank of members.");

        public static readonly Text GradeAbove = new("guild.grade.above",
            "[Guilda] Não podes mudar o cargo de quem tem o teu cargo ou acima, nem dar um cargo acima do teu.",
            "[Guild] You cannot change the rank of someone at your rank or above, nor give a rank above your own.");

        public static readonly Text GradeOwner = new("guild.grade.owner",
            "[Guilda] O cargo do dono da guilda não muda.",
            "[Guild] The rank of the owner of the guild does not change.");

        public static readonly Text GradeDone = new("guild.grade.done",
            "[Guilda] {0} passou a ter o cargo {1}.",
            "[Guild] {0} now has rank {1}.");
    }
}
