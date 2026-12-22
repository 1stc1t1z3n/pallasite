using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The answers of the commands any player may use</summary>
    public static class Commands
    {
        public static readonly Text LanguageUsage = new("commands.language-usage",
            "Uso: /language pt|en",
            "Usage: /language pt|en");

        public static readonly Text LanguageChanged = new("commands.language-changed",
            "Idioma: português.",
            "Language: English.");

        public static readonly Text LanguageNotSaved = new("commands.language-not-saved",
            "Não foi possível guardar o idioma: só fica até saíres. Tenta outra vez mais tarde.",
            "The language could not be saved: it lasts until you log out. Try again later.");
    }
}
