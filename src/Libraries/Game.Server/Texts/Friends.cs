using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The friends list and the block list</summary>
    public static class Friends
    {
        public static readonly Text NotReadYet = new("friends.not-read-yet",
            "A lista de amigos ainda está a ser lida. Tenta daqui a um momento.",
            "The friends list is still being read. Try again in a moment.");

        public static readonly Text Self = new("friends.self",
            "Não podes adicionar-te a ti próprio.",
            "You cannot add yourself.");

        public static readonly Text Already = new("friends.already",
            "{0} já é teu amigo.",
            "{0} is already your friend.");

        public static readonly Text Full = new("friends.full",
            "A tua lista de amigos está cheia ({0}).",
            "Your friends list is full ({0}).");

        public static readonly Text Unknown = new("friends.unknown",
            "Não existe nenhum personagem com o nome {0}.",
            "There is no character called {0}.");

        public static readonly Text RequestSent = new("friends.request-sent",
            "Pedido de amizade enviado a {0}.",
            "Friend request sent to {0}.");

        public static readonly Text RequestPending = new("friends.request-pending",
            "Já pediste a amizade de {0}: espera pela resposta.",
            "You already asked {0}: wait for the answer.");

        public static readonly Text TooFast = new("friends.too-fast",
            "Estás a pedir amizades depressa de mais. Espera um pouco.",
            "You are sending friend requests too fast. Wait a moment.");

        public static readonly Text NoAnswer = new("friends.no-answer",
            "{0} não respondeu ao teu pedido de amizade.",
            "{0} did not answer your friend request.");

        public static readonly Text Refused = new("friends.refused",
            "{0} recusou o teu pedido de amizade.",
            "{0} refused your friend request.");

        public static readonly Text Added = new("friends.added",
            "{0} é agora teu amigo.",
            "{0} is now your friend.");

        public static readonly Text NoRequest = new("friends.no-request",
            "Esse pedido de amizade já não existe.",
            "That friend request no longer exists.");

        public static readonly Text NotSaved = new("friends.not-saved",
            "Não foi possível guardar a amizade. Tenta outra vez mais tarde.",
            "The friendship could not be saved. Try again later.");
    }
}
