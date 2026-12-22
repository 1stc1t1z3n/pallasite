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
    // The storage (safebox) of the account (S2-60)
    public static readonly Text StorageConflict = new("storage.conflict",
        "O armazém mudou noutro sítio: o movimento foi recusado. Abre-o outra vez.",
        "The storage changed elsewhere: the move was refused. Open it again.");

    public static readonly Text StorageOpenElsewhere = new("storage.open-elsewhere",
        "O armazém já está aberto noutra personagem da tua conta.",
        "Your storage is already open on another character of your account.");

    public static readonly Text StorageNotNow = new("storage.not-now",
        "Não podes abrir o armazém agora.",
        "You cannot open the storage now.");

    public static readonly Text StorageLocked = new("storage.locked",
        "Demasiadas palavras-passe erradas. O armazém fica bloqueado durante {0} minutos.",
        "Too many wrong passwords. The storage is locked for {0} minutes.");

    public static readonly Text StorageCannotStore = new("storage.cannot-store",
        "Este item não pode ser guardado no armazém.",
        "This item cannot be stored in the storage.");

    public static readonly Text StorageBagFull = new("storage.bag-full",
        "Não tens espaço no inventário.",
        "You have no room in your inventory.");

    public static readonly Text StorageBadPassword = new("storage.bad-password",
        "A palavra-passe do armazém tem de ter entre 1 e {0} caracteres, sem espaços.",
        "The storage password must be 1 to {0} characters, without spaces.");

    public static readonly Text StoragePasswordChanged = new("storage.password-changed",
        "A palavra-passe do armazém foi alterada.",
        "The storage password was changed.");

    public static readonly Text StorageFailed = new("storage.failed",
        "O armazém não pôde ser gravado. Tenta outra vez mais tarde.",
        "The storage could not be saved. Try again later.");

    public static readonly Text MallNotAvailable = new("mall.not-available",
        "A loja de itens ainda não está disponível.",
        "The item shop storage is not available yet.");
}
