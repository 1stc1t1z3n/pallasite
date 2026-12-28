using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Guilds</summary>
    public static class Guild
    {
        public static readonly Text NotInGuild = new("guild.not-in-guild",
            "[Guild] Não pertences a nenhuma Guild.",
            "[Guild] You are not in a guild.");

        public static readonly Text NotEnoughExperience = new("guild.not-enough-experience",
            "[Guild] Não tens experiência suficiente.",
            "[Guild] You do not have enough experience.");

        public static readonly Text MaxLevel = new("guild.max-level",
            "[Guild] A Guild já está no nível máximo.",
            "[Guild] The guild is already at the maximum level.");

        public static readonly Text PlayerNotFound = new("guild.player-not-found",
            "[Guild] Esse jogador não foi encontrado.",
            "[Guild] That player was not found.");

        public static readonly Text CannotReceiveInvites = new("guild.cannot-receive-invites",
            "[Guild] O outro jogador não pode receber convites neste momento.",
            "[Guild] That player cannot receive invitations right now.");

        public static readonly Text NoInvitePermission = new("guild.no-invite-permission",
            "[Guild] Não tens permissão para convidar membros.",
            "[Guild] You are not allowed to invite members.");

        public static readonly Text OtherEmpire = new("guild.other-empire",
            "[Guild] Não podes convidar jogadores de outro reino.",
            "[Guild] You cannot invite players of another empire.");

        public static readonly Text Full = new("guild.full",
            "[Guild] A Guild já tem o número máximo de membros.",
            "[Guild] The guild already has the maximum number of members.");

        public static readonly Text LeftRecently = new("guild.left-recently",
            "[Guild] Quem saiu de uma Guild há menos de {0} dia(s) não pode ser convidado.",
            "[Guild] A player who left a guild less than {0} day(s) ago cannot be invited.");

        public static readonly Text DisbandedRecently = new("guild.disbanded-recently",
            "[Guild] Quem dissolveu uma Guild há menos de {0} dia(s) não pode ser convidado.",
            "[Guild] A player who disbanded a guild less than {0} day(s) ago cannot be invited.");

        public static readonly Text AlreadyInGuild = new("guild.already-in-guild",
            "[Guild] O outro jogador já pertence a outra Guild.",
            "[Guild] That player is already in another guild.");

        public static readonly Text NoLeaderPermission = new("guild.no-leader-permission",
            "[Guild] Só o dono da Guild nomeia e retira líderes.",
            "[Guild] Only the owner of the guild appoints and removes leaders.");

        public static readonly Text OwnerLeaderLocked = new("guild.owner-leader-locked",
            "[Guild] Não podes alterar o estado de líder do dono da Guild.",
            "[Guild] You cannot change the leader status of the guild's owner.");

        public static readonly Text NotMember = new("guild.not-member",
            "[Guild] Esse jogador não é membro da tua Guild.",
            "[Guild] That player is not a member of your guild.");

        public static readonly Text NoNewsPermission = new("guild.no-news-permission",
            "[Guild] Não tens permissão para criar notícias da Guild.",
            "[Guild] You are not allowed to post guild news.");

        public static readonly Text BadNews = new("guild.bad-news",
            "[Guild] Uma notícia não pode ter o carácter |.",
            "[Guild] A news entry cannot contain the character |.");

        public static readonly Text NewsCannotDelete = new("guild.news-cannot-delete",
            "[Guild] Esta mensagem não pode ser apagada.",
            "[Guild] This message cannot be deleted.");

        public static readonly Text NoRankPermission = new("guild.no-rank-permission",
            "[Guild] Não tens permissão para alterar um cargo.",
            "[Guild] You are not allowed to change a rank.");

        public static readonly Text LeaderRankLocked = new("guild.leader-rank-locked",
            "[Guild] Não podes alterar as permissões do líder da Guild.",
            "[Guild] You cannot change the permissions of the guild leader.");

        public static readonly Text NoRenamePermission = new("guild.no-rename-permission",
            "[Guild] Não tens permissão para mudar o nome de um cargo.",
            "[Guild] You are not allowed to rename a rank.");

        public static readonly Text LeaderRankNameLocked = new("guild.leader-rank-name-locked",
            "[Guild] Não podes mudar o nome do cargo de líder da Guild.",
            "[Guild] You cannot rename the guild leader's rank.");

        public static readonly Text InvalidName = new("guild.invalid-name",
            "[Guild] O nome da Guild tem de ter de 2 a 12 letras ou algarismos.",
            "[Guild] The guild name must have 2 to 12 letters or digits.");

        public static readonly Text CreateAfterDisband = new("guild.create-after-disband",
            "[Guild] Depois de dissolveres uma Guild, não podes criar outra durante {0} dia(s).",
            "[Guild] After disbanding a guild, you cannot create a new one for {0} day(s).");

        public static readonly Text CreateAfterLeave = new("guild.create-after-leave",
            "[Guild] Depois de saíres de uma Guild, não podes criar outra durante {0} dia(s).",
            "[Guild] After leaving a guild, you cannot create a new one for {0} day(s).");

        public static readonly Text NameInUse = new("guild.name-in-use",
            "[Guild] Esse nome de Guild já está a ser usado.",
            "[Guild] That guild name is already in use.");

        public static readonly Text AlreadyInAGuild = new("guild.already-in-a-guild",
            "[Guild] Já pertences a uma Guild.",
            "[Guild] You are already in a guild.");

        public static readonly Text NotFound = new("guild.not-found",
            "[Guild] A Guild não foi encontrada.",
            "[Guild] The guild was not found.");

        public static readonly Text OwnerCannotLeave = new("guild.owner-cannot-leave",
            "[Guild] O dono não pode sair da Guild: tem de a dissolver ou passar a outro membro.",
            "[Guild] The owner cannot leave the guild: disband it or hand it over to another member first.");

        public static readonly Text ManagerHello = new("guild.manager.hello",
            "Sou o responsável pelas Guilds desta aldeia.\nFundar uma Guild exige nível {0} e {1} Yang.",
            "I look after the guilds of this village.\nFounding a guild takes level {0} and {1} Yang.");

        public static readonly Text ChoiceFound = new("guild.choice.found", "Fundar uma Guild", "Found a guild");

        public static readonly Text ChoiceDisband = new("guild.choice.disband", "Dissolver a minha Guild", "Disband my guild");

        public static readonly Text ChoiceClose = new("guild.choice.close", "Fechar", "Close");

        public static readonly Text ChoiceContinue = new("guild.choice.continue", "Continuar", "Continue");

        public static readonly Text ChoiceCancel = new("guild.choice.cancel", "Cancelar", "Cancel");

        public static readonly Text ChoiceDisbandYes = new("guild.choice.disband-yes", "Dissolver", "Disband");

        public static readonly Text FoundAsk = new("guild.found.ask",
            "Vais pagar {0} Yang.\nA seguir, escolhe o nome da Guild na janela que se abre.",
            "You will pay {0} Yang.\nNext, choose the guild's name in the window that opens.");

        public static readonly Text FoundInGuild = new("guild.found.in-guild",
            "Já pertences a uma Guild.", "You are in a guild already.");

        public static readonly Text FoundLevel = new("guild.found.level",
            "Precisas de nível {0} para fundar uma Guild.", "You need level {0} to found a guild.");

        public static readonly Text FoundGold = new("guild.found.gold",
            "Precisas de {0} Yang para fundar uma Guild.", "You need {0} Yang to found a guild.");

        public static readonly Text FoundWithdrawn = new("guild.found.withdrawn",
            "[Guild] Quem saiu de uma Guild não pode fundar outra durante {0} dia(s).",
            "[Guild] After leaving a guild you cannot found one for {0} day(s).");

        public static readonly Text FoundDisbanded = new("guild.found.disbanded",
            "[Guild] Quem dissolveu uma Guild não pode fundar outra durante {0} dia(s).",
            "[Guild] After disbanding a guild you cannot found one for {0} day(s).");

        public static readonly Text FoundNameInvalid = new("guild.found.name-invalid",
            "[Guild] O nome deve ter entre {0} e {1} letras ou algarismos, sem acentos nem espaços.",
            "[Guild] The name must have {0} to {1} letters or digits, with no accents or spaces.");

        public static readonly Text FoundNameTaken = new("guild.found.name-taken",
            "[Guild] Já existe uma Guild com esse nome.", "[Guild] A guild with that name exists already.");

        public static readonly Text FoundFailed = new("guild.found.failed",
            "[Guild] Não foi possível fundar a Guild. Não pagaste nada.",
            "[Guild] The guild could not be founded. You paid nothing.");

        public static readonly Text Founded = new("guild.found.done",
            "[Guild] A Guild {0} foi fundada. És o líder.", "[Guild] The guild {0} was founded. You are its leader.");

        public static readonly Text MoneyDeposited = new("guild.money.deposited",
            "[Guild] Depositaste {0} yang no cofre da Guild.", "[Guild] You put {0} yang into the guild's money.");
        public static readonly Text MoneyWithdrawn = new("guild.money.withdrawn",
            "[Guild] Levantaste {0} yang do cofre da Guild.", "[Guild] You took {0} yang from the guild's money.");
        public static readonly Text MoneyNotOwner = new("guild.money.not-owner",
            "[Guild] Só o dono da Guild levanta o dinheiro da Guild.", "[Guild] Only the owner of the guild takes its money.");
        public static readonly Text MoneyNotEnoughYang = new("guild.money.not-enough-yang",
            "[Guild] Não tens esse yang.", "[Guild] You do not have that much yang.");
        public static readonly Text MoneyNotEnough = new("guild.money.not-enough",
            "[Guild] A Guild não tem esse yang.", "[Guild] The guild does not have that much yang.");
        public static readonly Text MoneyFull = new("guild.money.full",
            "[Guild] O cofre da Guild não leva tanto.", "[Guild] The guild's money cannot take that much.");
        public static readonly Text MoneyTooRich = new("guild.money.too-rich",
            "[Guild] Não podes ficar com tanto yang.", "[Guild] You cannot hold that much yang.");
        public static readonly Text MoneyRefused = new("guild.money.refused",
            "[Guild] Não foi possível mexer no dinheiro da Guild. Tenta de novo.", "[Guild] The guild's money could not be changed. Try again.");
        public static readonly Text MoneyWarning = new("guild.money.warning",
            "[Guild] Levantamentos da Guild {2} nas últimas 24 horas: {1} yang (o último por {0}).", "[Guild] Withdrawals from guild {2} in the last 24 hours: {1} yang (the last by {0}).");

        public static readonly Text DisbandNotLeader = new("guild.disband.not-leader",
            "Só o dono da Guild a pode dissolver.", "Only the owner of the guild can disband it.");

        public static readonly Text DisbandHasMoney = new("guild.disband.has-money",
            "Levanta primeiro o dinheiro da Guild.", "Take the Guild's money out first.");

        public static readonly Text DisbandNoGuild = new("guild.disband.no-guild",
            "Não pertences a nenhuma Guild.", "You are not in a guild.");

        public static readonly Text DisbandAsk = new("guild.disband.ask",
            "Dissolver a Guild {0}?\nOs membros saem e ninguém pode fundar ou entrar noutra Guild durante {1} dia(s).",
            "Disband the guild {0}?\nThe members leave and nobody can found or join a guild for {1} day(s).");

        public static readonly Text Disbanded = new("guild.disband.done",
            "[Guild] A Guild {0} foi dissolvida.", "[Guild] The guild {0} was disbanded.");

        public static readonly Text FoundBusy = new("guild.found.busy",
            "[Guild] Não podes fundar uma Guild durante uma troca ou numa loja.",
            "[Guild] You cannot found a guild during a trade or in a shop.");

        public static readonly Text NoLongerMember = new("guild.no-longer-member",
            "Já não pertences a essa Guild.",
            "You are no longer in that guild.");

        public static readonly Text Left = new("guild.left",
            "[Guild] Saíste da Guild {0}. Aguarda {1} dia(s) antes de entrares noutra ou fundares uma.",
            "[Guild] You left the guild {0}. Wait {1} day(s) before joining another or founding one.");

        /// <summary>The names of the ranks of a new guild, in the language of its founder (the packet takes 8 characters)</summary>
        public static readonly Text RankLeader = new("guild.rank.leader", "Líder", "Leader");

        public static readonly Text RankMember = new("guild.rank.member", "Membro", "Member");

        public static readonly Text LeaveOwner = new("guild.leave.owner",
            "[Guild] O dono da Guild não pode sair: dissolve a Guild.",
            "[Guild] The owner of the guild cannot leave: disband the guild.");

        public static readonly Text LeaveAtWar = new("guild.leave.at-war",
            "[Guild] Não podes sair da Guild enquanto ela está em guerra.",
            "[Guild] You cannot leave the guild while it is at war.");

        public static readonly Text ExpelNoRight = new("guild.expel.no-right",
            "[Guild] O teu cargo não pode expulsar membros.",
            "[Guild] Your rank cannot expel members.");

        public static readonly Text ExpelNotMember = new("guild.expel.not-member",
            "[Guild] Esse jogador não é membro da tua Guild.",
            "[Guild] That player is not a member of your guild.");

        public static readonly Text ExpelOwner = new("guild.expel.owner",
            "[Guild] O dono da Guild não pode ser expulso.",
            "[Guild] The owner of the guild cannot be expelled.");

        public static readonly Text ExpelSelf = new("guild.expel.self",
            "[Guild] Para saíres da Guild usa o comando de sair.",
            "[Guild] To leave the guild use the leave command.");

        public static readonly Text ExpelAtWar = new("guild.expel.at-war",
            "[Guild] Não podes expulsar membros enquanto a Guild está em guerra.",
            "[Guild] You cannot expel members while the guild is at war.");

        public static readonly Text ExpelDone = new("guild.expel.done",
            "[Guild] {0} foi expulso da Guild.",
            "[Guild] {0} was expelled from the guild.");

        public static readonly Text Expelled = new("guild.expelled",
            "[Guild] Foste expulso da Guild {0}. Aguarda {1} dia(s) antes de entrares noutra ou fundares uma.",
            "[Guild] You were expelled from the guild {0}. Wait {1} day(s) before joining another or founding one.");

        public static readonly Text DonationRefused = new("guild.donation-refused",
            "[Guild] A Guild mudou entretanto: não te foi retirada experiência. Tenta outra vez.",
            "[Guild] The guild changed meanwhile: no experience was taken. Try again.");

        public static readonly Text TooFast = new("guild.too-fast",
            "[Guild] Aguarda um momento antes do próximo comando da Guild.",
            "[Guild] Wait a moment before the next guild command.");

        public static readonly Text ExpelAbove = new("guild.expel.above",
            "[Guild] Não podes expulsar quem tem o teu cargo ou acima.",
            "[Guild] You cannot expel a member of your own rank or above.");

        public static readonly Text GradeNoRight = new("guild.grade.no-right",
            "[Guild] Só o dono da Guild muda o cargo dos membros.",
            "[Guild] Only the owner of the guild changes the rank of members.");

        public static readonly Text GradeOwner = new("guild.grade.owner",
            "[Guild] O cargo do dono da Guild não muda.",
            "[Guild] The rank of the owner of the guild does not change.");

        public static readonly Text GradeDone = new("guild.grade.done",
            "[Guild] {0} passou a ter o cargo {1}.",
            "[Guild] {0} now has rank {1}.");
    }
}
