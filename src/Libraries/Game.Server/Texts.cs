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

    public static readonly Text BagFull = new("bag.full",
        "Não tens espaço no inventário.",
        "You have no room in your bag.");

    public static readonly Text PickedUp = new("bag.picked-up",
        "Apanhaste {0}x {1}.",
        "You picked up {0}x {1}.");

    public static readonly Text PickedUpPartly = new("bag.picked-up-partly",
        "Apanhaste {0}x {1}; o resto ficou no chão porque não cabe no inventário.",
        "You picked up {0}x {1}; the rest stays on the ground because it does not fit in your bag.");

    public static readonly Text LanguageNotSaved = new("language.not-saved",
        "Não foi possível guardar o idioma: só fica até saíres. Tenta outra vez mais tarde.",
        "The language could not be saved: it lasts until you log out. Try again later.");

    // What a player reads when the client asks for a feature the server does not have yet (S2-18): the packet is read,
    // nothing else happens. A feature that arrives takes its packets out of NotAvailableYetHandlers.
    public static readonly Text FriendsSelf = new("friends.self",
        "Não podes adicionar-te a ti próprio.",
        "You cannot add yourself.");

    public static readonly Text FriendsAlready = new("friends.already",
        "{0} já é teu amigo.",
        "{0} is already your friend.");

    public static readonly Text FriendsFull = new("friends.full",
        "A tua lista de amigos está cheia ({0}).",
        "Your friends list is full ({0}).");

    public static readonly Text FriendsUnknown = new("friends.unknown",
        "Não existe nenhum personagem com o nome {0}.",
        "There is no character called {0}.");

    public static readonly Text FriendsRequestSent = new("friends.request-sent",
        "Pedido de amizade enviado a {0}.",
        "Friend request sent to {0}.");

    public static readonly Text FriendsRequestPending = new("friends.request-pending",
        "Já pediste a amizade de {0}: espera pela resposta.",
        "You already asked {0}: wait for the answer.");

    public static readonly Text FriendsTooFast = new("friends.too-fast",
        "Estás a pedir amizades depressa de mais. Espera um pouco.",
        "You are sending friend requests too fast. Wait a moment.");

    public static readonly Text FriendsNoAnswer = new("friends.no-answer",
        "{0} não respondeu ao teu pedido de amizade.",
        "{0} did not answer your friend request.");

    public static readonly Text FriendsRefused = new("friends.refused",
        "{0} recusou o teu pedido de amizade.",
        "{0} refused your friend request.");

    public static readonly Text FriendsAdded = new("friends.added",
        "{0} é agora teu amigo.",
        "{0} is now your friend.");

    public static readonly Text FriendsNoRequest = new("friends.no-request",
        "Esse pedido de amizade já não existe.",
        "That friend request no longer exists.");

    public static readonly Text FriendsNotSaved = new("friends.not-saved",
        "Não foi possível guardar a amizade. Tenta outra vez mais tarde.",
        "The friendship could not be saved. Try again later.");

    public static readonly Text BlockModeSaved = new("block-mode.not-saved",
        "Não foi possível guardar o bloqueio.",
        "The block setting could not be saved.");

    public static readonly Text StorageNotAvailable = new("storage.not-available",
        "O armazém ainda não está disponível.",
        "Storage is not available yet.");

    public static readonly Text PrivateShopNotAvailable = new("private-shop.not-available",
        "As lojas privadas ainda não estão disponíveis.",
        "Private shops are not available yet.");
}
