using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The storage</summary>
    public static class Storage
    {
        public static readonly Text NotAvailable = new("storage.not-available",
            "O armazém ainda não está disponível.",
            "Storage is not available yet.");
    }
}
