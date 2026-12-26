using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Duels (/pvp and its commands)</summary>
    public static class Duels
    {
        public static readonly Text NotFound = new("pvp.not-found",
            "Jogador não encontrado.",
            "Player not found.");

        public static readonly Text TooFar = new("pvp.too-far",
            "{0} está longe de mais para um duelo: tem de estar no mesmo mapa e à vista.",
            "{0} is too far away for a duel: they must be on the same map and in view.");

        public static readonly Text SafeZone = new("pvp.safe-zone",
            "Não há duelos numa zona segura: nenhum dos dois pode lá estar.",
            "No duels in a safe zone: neither of you can be in one.");

        public static readonly Text SameParty = new("pvp.same-party",
            "Não podes desafiar {0} para um duelo: estão no mesmo grupo.",
            "You cannot challenge {0} to a duel: you are in the same party.");

        public static readonly Text TargetBusy = new("pvp.target-busy",
            "Já desafiaste {0} há pouco. Tenta outra vez daqui a pouco.",
            "You challenged {0} a moment ago. Try again in a moment.");

        public static readonly Text AskerBusy = new("pvp.asker-busy",
            "Aguarda alguns segundos antes de desafiar outra vez.",
            "Wait a few seconds before challenging again.");

        public static readonly Text TooMany = new("pvp.too-many",
            "Já tens {0} desafios à espera de resposta. Aguarda ou retira um.",
            "You already have {0} challenges waiting for an answer. Wait, or take one back.");

        public static readonly Text TargetFull = new("pvp.target-full",
            "{0} já tem {1} desafios à espera de resposta.",
            "{0} already has {1} challenges waiting for an answer.");

        public static readonly Text Blocked = new("pvp.blocked",
            "{0} não aceita duelos.",
            "{0} takes no duels.");

        public static readonly Text BlockedNow = new("pvp.blocked-now",
            "{0} não está a aceitar duelos neste momento.",
            "{0} is not taking duels right now.");

        public static readonly Text Left = new("pvp.left",
            "O desafio com {0} terminou: saiu do jogo ou mudou de mapa.",
            "The challenge with {0} ended: they left the game or changed map.");

        public static readonly Text BlockOn = new("pvp.block-on",
            "Já não recebes desafios para duelos. Podes voltar a ativá-los.",
            "You no longer get duel challenges. You can turn them back on.");

        public static readonly Text BlockOff = new("pvp.block-off",
            "Voltas a receber desafios para duelos.",
            "You get duel challenges again.");

        public static readonly Text AlreadyAsked = new("pvp.already-asked",
            "Já desafiaste {0}. Aguarda a resposta.",
            "You already challenged {0}. Wait for the answer.");

        public static readonly Text Challenged = new("pvp.challenged",
            "{0} desafiou-te para um duelo. Aceita ou recusa. O pedido expira em {1} minutos.",
            "{0} challenged you to a duel. Accept or refuse. The request expires in {1} minutes.");

        public static readonly Text ChallengeSent = new("pvp.challenge-sent",
            "Desafiaste {0} para um duelo.",
            "You challenged {0} to a duel.");

        public static readonly Text Started = new("pvp.started",
            "O duelo com {0} começou!",
            "The duel with {0} has begun!");

        public static readonly Text Refused = new("pvp.refused",
            "{0} recusou o teu desafio.",
            "{0} refused your challenge.");

        public static readonly Text RefusedYou = new("pvp.refused-you",
            "Recusaste o desafio de {0}.",
            "You refused the challenge of {0}.");

        public static readonly Text Withdrawn = new("pvp.withdrawn",
            "{0} retirou o desafio.",
            "{0} withdrew the challenge.");

        public static readonly Text WithdrawnYou = new("pvp.withdrawn-you",
            "Retiraste o desafio a {0}.",
            "You withdrew your challenge to {0}.");

        public static readonly Text NothingToRefuse = new("pvp.nothing-to-refuse",
            "Não há nenhum desafio pendente com {0}.",
            "There is no waiting challenge with {0}.");

        public static readonly Text Expired = new("pvp.expired",
            "O desafio com {0} expirou.",
            "The challenge with {0} expired.");
    }
}
