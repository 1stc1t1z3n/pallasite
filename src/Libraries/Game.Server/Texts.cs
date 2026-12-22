using Pallasite.API;

namespace Pallasite.Game;

/// <summary>
/// The texts the core sends to players, in European Portuguese and in English (<see cref="Text"/>). One field per text;
/// a plugin declares its own the same way. <c>TextsTests</c> checks every field of this class.
/// </summary>
public static class Texts
{
    public static readonly Text LanguageUsage = new("language.usage",
        "Uso: /language pt|en",
        "Usage: /language pt|en");

    public static readonly Text LanguageChanged = new("language.changed",
        "Idioma: português.",
        "Language: English.");

    public static readonly Text LanguageNotSaved = new("language.not-saved",
        "Não foi possível guardar o idioma: só fica até saíres. Tenta outra vez mais tarde.",
        "The language could not be saved: it lasts until you log out. Try again later.");

    // What a player reads when the client asks for a feature the server does not have yet (S2-18): the packet is read,
    // nothing else happens. A feature that arrives takes its packets out of NotAvailableYetHandlers.
    public static readonly Text FriendsNotAvailable = new("friends.not-available",
        "A lista de amigos ainda não está disponível.",
        "The friends list is not available yet.");

    public static readonly Text StorageNotAvailable = new("storage.not-available",
        "O armazém ainda não está disponível.",
        "Storage is not available yet.");

    public static readonly Text PrivateShopNotAvailable = new("private-shop.not-available",
        "As lojas privadas ainda não estão disponíveis.",
        "Private shops are not available yet.");

    // Duels by /pvp (S2-53)
    public static readonly Text PvpNotFound = new("pvp.not-found",
        "Jogador não encontrado.",
        "Player not found.");

    public static readonly Text PvpTooFar = new("pvp.too-far",
        "{0} está longe de mais para um duelo: tem de estar no mesmo mapa e à vista.",
        "{0} is too far away for a duel: they must be on the same map and in view.");

    public static readonly Text PvpSameParty = new("pvp.same-party",
        "Não podes desafiar {0} para um duelo: estão no mesmo grupo.",
        "You cannot challenge {0} to a duel: you are in the same party.");

    public static readonly Text PvpTargetBusy = new("pvp.target-busy",
        "{0} acabou de receber um desafio. Tenta outra vez daqui a pouco.",
        "{0} was just challenged. Try again in a moment.");

    public static readonly Text PvpAlreadyAsked = new("pvp.already-asked",
        "Já desafiaste {0}. Aguarda a resposta.",
        "You already challenged {0}. Wait for the answer.");

    public static readonly Text PvpChallenged = new("pvp.challenged",
        "{0} desafiou-te para um duelo. Usa /pvp {0} para aceitar ou /pvp_refuse {0} para recusar. O pedido expira em {1} segundos.",
        "{0} challenged you to a duel. Use /pvp {0} to accept or /pvp_refuse {0} to refuse. The request expires in {1} seconds.");

    public static readonly Text PvpChallengeSent = new("pvp.challenge-sent",
        "Desafiaste {0} para um duelo.",
        "You challenged {0} to a duel.");

    public static readonly Text PvpStarted = new("pvp.started",
        "O duelo com {0} começou!",
        "The duel with {0} has begun!");

    public static readonly Text PvpRefused = new("pvp.refused",
        "{0} recusou o teu desafio.",
        "{0} refused your challenge.");

    public static readonly Text PvpRefusedYou = new("pvp.refused-you",
        "Recusaste o desafio de {0}.",
        "You refused the challenge of {0}.");

    public static readonly Text PvpWithdrawn = new("pvp.withdrawn",
        "{0} retirou o desafio.",
        "{0} withdrew the challenge.");

    public static readonly Text PvpWithdrawnYou = new("pvp.withdrawn-you",
        "Retiraste o desafio a {0}.",
        "You withdrew your challenge to {0}.");

    public static readonly Text PvpNothingToRefuse = new("pvp.nothing-to-refuse",
        "Não há nenhum desafio pendente com {0}.",
        "There is no waiting challenge with {0}.");

    public static readonly Text PvpExpired = new("pvp.expired",
        "O desafio com {0} expirou.",
        "The challenge with {0} expired.");
}
