using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Guild wars (docs/design/guild-wars.md)</summary>
    public static class War
    {
        public static readonly Text NoGuild = new("war.no-guild",
            "Não pertences a nenhuma guilda.",
            "You are not in a guild.");

        public static readonly Text NotLeader = new("war.not-leader",
            "Só o líder da guilda pode declarar guerra ou responder a uma declaração.",
            "Only the guild leader can declare a war or answer a declaration.");

        public static readonly Text TypeUnavailable = new("war.type-unavailable",
            "Esse tipo de guerra ainda não está disponível.",
            "That kind of war is not available yet.");

        public static readonly Text OwnBusy = new("war.own-busy",
            "A tua guilda já está numa guerra.",
            "Your guild is already in a war.");

        public static readonly Text UnknownGuild = new("war.unknown-guild",
            "Não existe nenhuma guilda chamada {0}.",
            "There is no guild called {0}.");

        public static readonly Text Self = new("war.self",
            "Não podes declarar guerra à tua própria guilda.",
            "You cannot declare war on your own guild.");

        public static readonly Text TargetBusy = new("war.target-busy",
            "A guilda {0} já está noutra guerra.",
            "The guild {0} is already in another war.");

        public static readonly Text Already = new("war.already",
            "Já existe uma guerra declarada entre as duas guildas.",
            "There is already a war declared between the two guilds.");

        public static readonly Text Cooldown = new("war.cooldown",
            "Tens de esperar {0} minuto(s) antes de declarar guerra a {1} outra vez.",
            "Wait {0} minute(s) before declaring war on {1} again.");

        public static readonly Text CannotFightOwn = new("war.cannot-fight-own",
            "A tua guilda precisa de pelo menos {0} membros e de pontos de classificação para fazer guerra.",
            "Your guild needs at least {0} members and ladder points to fight a war.");

        public static readonly Text CannotFightTheirs = new("war.cannot-fight-theirs",
            "A guilda {0} precisa de pelo menos {1} membros e de pontos de classificação para fazer guerra.",
            "The guild {0} needs at least {1} members and ladder points to fight a war.");

        public static readonly Text LeaderOffline = new("war.leader-offline",
            "O líder da guilda {0} não está online.",
            "The leader of the guild {0} is not online.");

        public static readonly Text Declared = new("war.declared",
            "Declaraste guerra à guilda {0}. À espera da resposta.",
            "You declared war on the guild {0}. Waiting for the answer.");

        public static readonly Text Asked = new("war.asked",
            "A guilda {0} declarou-te guerra.",
            "The guild {0} declared war on you.");

        public static readonly Text NoDeclaration = new("war.no-declaration",
            "A guilda {0} não te declarou guerra.",
            "The guild {0} did not declare war on you.");

        public static readonly Text RefusedBy = new("war.refused-by",
            "A guilda {0} recusou a guerra.",
            "The guild {0} refused the war.");

        public static readonly Text Refused = new("war.refused",
            "Recusaste a guerra da guilda {0}.",
            "You refused the war of the guild {0}.");

        public static readonly Text Expired = new("war.expired",
            "A declaração de guerra entre {0} e {1} expirou sem resposta.",
            "The war declaration between {0} and {1} ran out without an answer.");

        public static readonly Text Accepted = new("war.accepted",
            "A guerra entre {0} e {1} começa dentro de {2} segundo(s).",
            "The war between {0} and {1} starts in {2} second(s).");

        public static readonly Text Cancelled = new("war.cancelled",
            "A guerra entre {0} e {1} foi cancelada: uma das guildas já não pode lutar.",
            "The war between {0} and {1} was cancelled: one of the guilds can no longer fight.");

        public static readonly Text Started = new("war.started",
            "A guerra contra a guilda {0} começou! Dura {1} minuto(s).",
            "The war against the guild {0} started! It lasts {1} minute(s).");

        public static readonly Text Won = new("war.won",
            "A tua guilda ganhou a guerra contra {0}: {1} a {2}.",
            "Your guild won the war against {0}: {1} to {2}.");

        public static readonly Text Lost = new("war.lost",
            "A tua guilda perdeu a guerra contra {0}: {1} a {2}.",
            "Your guild lost the war against {0}: {1} to {2}.");

        public static readonly Text Draw = new("war.draw",
            "A guerra contra {0} acabou empatada: {1} a {2}.",
            "The war against {0} ended in a draw: {1} to {2}.");

        public static readonly Text Ladder = new("war.ladder",
            "Pontos de classificação da guilda: {0}.",
            "Guild ladder points: {0}.");

        public static readonly Text Gone = new("war.gone",
            "A guilda {0} deixou de existir: a guerra terminou.",
            "The guild {0} no longer exists: the war is over.");

        public static readonly Text Failed = new("war.failed",
            "Não foi possível tratar da guerra agora. Tenta outra vez mais tarde.",
            "The war could not be handled now. Try again later.");

        public static readonly Text BusyNow = new("war.busy-now",
            "Aguarda: a tua guilda está a tratar de outra guerra.",
            "Wait: your guild is handling another war.");

        public static readonly Text NotReady = new("war.not-ready",
            "As guerras ainda não estão disponíveis. Tenta outra vez dentro de instantes.",
            "The wars are not available yet. Try again in a moment.");

        public static readonly Text TooFast = new("war.too-fast",
            "Aguarda um momento antes do próximo comando de guerra.",
            "Wait a moment before the next war command.");

        public static readonly Text AskedTooMuch = new("war.asked-too-much",
            "A guilda {0} já tem pedidos de guerra a esperar resposta. Tenta mais tarde.",
            "The guild {0} already has war requests waiting for an answer. Try later.");

        public static readonly Text InviteAtWar = new("war.invite-at-war",
            "A guilda está em guerra e não pode convidar nem receber membros.",
            "The guild is at war and can neither invite nor take in members.");

        public static readonly Text InviteBlocked = new("war.invite-blocked",
            "Esse jogador não aceita convites de guilda.",
            "That player does not accept guild invites.");

        public static readonly Text DisbandAtWar = new("war.disband-at-war",
            "Não podes dissolver a guilda enquanto ela está em guerra.",
            "You cannot disband the guild while it is at war.");
    }
}
