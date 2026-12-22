using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Guilds</summary>
    public static class Guild
    {
        public static readonly Text NotInGuild = new("guild.not-in-guild",
            "[Guild] Não pertences a nenhuma guild.",
            "[Guild] You are not in a guild.");

        public static readonly Text NotEnoughExperience = new("guild.not-enough-experience",
            "[Guild] Não tens experiência suficiente.",
            "[Guild] You do not have enough experience.");

        public static readonly Text MaxLevel = new("guild.max-level",
            "[Guild] A guild já está no nível máximo.",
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
            "[Guild] A guild já tem o número máximo de membros.",
            "[Guild] The guild already has the maximum number of members.");

        public static readonly Text LeftRecently = new("guild.left-recently",
            "[Guild] Quem saiu de uma guild há menos de {0} dia(s) não pode ser convidado.",
            "[Guild] A player who left a guild less than {0} day(s) ago cannot be invited.");

        public static readonly Text DisbandedRecently = new("guild.disbanded-recently",
            "[Guild] Quem dissolveu uma guild há menos de {0} dia(s) não pode ser convidado.",
            "[Guild] A player who disbanded a guild less than {0} day(s) ago cannot be invited.");

        public static readonly Text AlreadyInGuild = new("guild.already-in-guild",
            "[Guild] O outro jogador já pertence a outra guild.",
            "[Guild] That player is already in another guild.");

        public static readonly Text NoLeaderPermission = new("guild.no-leader-permission",
            "[Guild] Não tens permissão para nomear um líder.",
            "[Guild] You are not allowed to appoint a leader.");

        public static readonly Text OwnerLeaderLocked = new("guild.owner-leader-locked",
            "[Guild] Não podes alterar o estado de líder do dono da guild.",
            "[Guild] You cannot change the leader status of the guild's owner.");

        public static readonly Text NotMember = new("guild.not-member",
            "[Guild] Esse jogador não é membro da tua guild.",
            "[Guild] That player is not a member of your guild.");

        public static readonly Text NoNewsPermission = new("guild.no-news-permission",
            "[Guild] Não tens permissão para criar notícias da guild.",
            "[Guild] You are not allowed to post guild news.");

        public static readonly Text NewsCannotDelete = new("guild.news-cannot-delete",
            "[Guild] Esta mensagem não pode ser apagada.",
            "[Guild] This message cannot be deleted.");

        public static readonly Text NoRankPermission = new("guild.no-rank-permission",
            "[Guild] Não tens permissão para alterar um cargo.",
            "[Guild] You are not allowed to change a rank.");

        public static readonly Text LeaderRankLocked = new("guild.leader-rank-locked",
            "[Guild] Não podes alterar as permissões do líder da guild.",
            "[Guild] You cannot change the permissions of the guild leader.");

        public static readonly Text NoRenamePermission = new("guild.no-rename-permission",
            "[Guild] Não tens permissão para mudar o nome de um cargo.",
            "[Guild] You are not allowed to rename a rank.");

        public static readonly Text LeaderRankNameLocked = new("guild.leader-rank-name-locked",
            "[Guild] Não podes mudar o nome do cargo de líder da guild.",
            "[Guild] You cannot rename the guild leader's rank.");

        public static readonly Text InvalidName = new("guild.invalid-name",
            "[Guild] O nome da guild tem de ter de 2 a 12 letras ou algarismos.",
            "[Guild] The guild name must have 2 to 12 letters or digits.");

        public static readonly Text CreateAfterDisband = new("guild.create-after-disband",
            "[Guild] Depois de dissolveres uma guild, não podes criar outra durante {0} dia(s).",
            "[Guild] After disbanding a guild, you cannot create a new one for {0} day(s).");

        public static readonly Text CreateAfterLeave = new("guild.create-after-leave",
            "[Guild] Depois de saíres de uma guild, não podes criar outra durante {0} dia(s).",
            "[Guild] After leaving a guild, you cannot create a new one for {0} day(s).");

        public static readonly Text NameInUse = new("guild.name-in-use",
            "[Guild] Esse nome de guild já está a ser usado.",
            "[Guild] That guild name is already in use.");

        public static readonly Text AlreadyInAGuild = new("guild.already-in-a-guild",
            "[Guild] Já pertences a uma guild.",
            "[Guild] You are already in a guild.");

        public static readonly Text NotFound = new("guild.not-found",
            "[Guild] A guild não foi encontrada.",
            "[Guild] The guild was not found.");

        public static readonly Text OwnerCannotLeave = new("guild.owner-cannot-leave",
            "[Guild] O dono não pode sair da guild: tem de a dissolver ou passar a outro membro.",
            "[Guild] The owner cannot leave the guild: disband it or hand it over to another member first.");
    }
}
