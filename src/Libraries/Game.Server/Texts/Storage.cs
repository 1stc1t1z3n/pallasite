using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The storage</summary>
    public static class Storage
    {
        /// <summary>The button of the storekeeper when the NPC has more than one thing to offer</summary>
        public static readonly Text ButtonName = new("storage.button-name", "Armazém", "Storage");

        public static readonly Text NotAvailable = new("storage.not-available",
            "O armazém ainda não está disponível.",
            "Storage is not available yet.");

        public static readonly Text Conflict = new("storage.conflict",
            "O armazém mudou noutro sítio: o movimento foi recusado. Abre-o outra vez.",
            "The storage changed elsewhere: the move was refused. Open it again.");

        public static readonly Text OpenElsewhere = new("storage.open-elsewhere",
            "O armazém já está aberto noutra personagem da tua conta.",
            "Your storage is already open on another character of your account.");

        public static readonly Text NeedsFee = new("storage.needs-fee",
            "Para abrires o armazém pela primeira vez precisas de {0} yang. Só pagas uma vez.",
            "To open the storage for the first time you need {0} yang. You pay only once.");

        public static readonly Text TooSoon = new("storage.too-soon",
            "Espera {0} segundos para voltares a abrir o armazém.",
            "Wait {0} seconds before you open the storage again.");

        public static readonly Text NotNow = new("storage.not-now",
            "Não podes abrir o armazém agora.",
            "You cannot open the storage now.");

        public static readonly Text Locked = new("storage.locked",
            "Demasiadas palavras-passe erradas. O armazém fica bloqueado durante {0} minutos.",
            "Too many wrong passwords. The storage is locked for {0} minutes.");

        public static readonly Text CannotStore = new("storage.cannot-store",
            "Este item não pode ser guardado no armazém.",
            "This item cannot be stored in the storage.");

        public static readonly Text BagFull = new("storage.bag-full",
            "Não tens espaço no inventário.",
            "You have no room in your inventory.");

        public static readonly Text BadPassword = new("storage.bad-password",
            "A palavra-passe do armazém tem de ter entre 1 e {0} caracteres, sem espaços.",
            "The storage password must be 1 to {0} characters, without spaces.");

        public static readonly Text PasswordChanged = new("storage.password-changed",
            "A palavra-passe do armazém foi alterada.",
            "The storage password was changed.");

        public static readonly Text Failed = new("storage.failed",
            "O armazém não pôde ser gravado. Tenta outra vez mais tarde.",
            "The storage could not be saved. Try again later.");

        public static readonly Text MallNotAvailable = new("mall.not-available",
            "A loja de itens ainda não está disponível.",
            "The item shop storage is not available yet.");
    }
}
