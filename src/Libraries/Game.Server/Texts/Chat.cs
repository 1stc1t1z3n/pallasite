using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The chat: blocks, shouts and text tags</summary>
    public static class Chat
    {
        public static readonly Text WhisperBlocked = new("chat.whisper-blocked",
            "{0} não aceita mensagens privadas.",
            "{0} does not accept private messages.");

        public static readonly Text WhisperNotSent = new("chat.whisper-not-sent",
            "A mensagem para {0} não foi entregue. Tenta outra vez daqui a pouco.",
            "The message to {0} was not delivered. Try again in a moment.");

        public static readonly Text Blocked = new("chat.blocked",
            "O teu chat está bloqueado.",
            "Your chat is blocked.");

        public static readonly Text BlockedHoursMinutesSeconds = new("chat.blocked-h-m-s",
            "Faltam {0} horas, {1} minutos e {2} segundos para o bloqueio de chat passar.",
            "Your chat block ends in {0} hours, {1} minutes and {2} seconds.");

        public static readonly Text BlockedHoursSeconds = new("chat.blocked-h-s",
            "Faltam {0} horas e {1} segundos para o teu bloqueio de chat passar.",
            "Your chat block ends in {0} hours and {1} seconds.");

        public static readonly Text BlockedMinutesSeconds = new("chat.blocked-m-s",
            "Faltam {0} minutos e {1} segundos para o teu bloqueio de chat passar.",
            "Your chat block ends in {0} minutes and {1} seconds.");

        public static readonly Text BlockedSeconds = new("chat.blocked-s",
            "Faltam {0} segundos para o bloqueio do chat acabar.",
            "Your chat block ends in {0} seconds.");

        public static readonly Text ShoutMinLevel = new("chat.shout-min-level",
            "Precisas de ser nível {0} para poderes usar o Chamar.",
            "You need to be level {0} to shout.");

        public static readonly Text ShoutTooSoon = new("chat.shout-too-soon",
            "Faltam {0} segundos para poderes voltar a usar o Chamar.",
            "You can shout again in {0} seconds.");

        public static readonly Text Needed = new("chat.needed",
            "Precisas de {0}.",
            "You need {0}.");

        public static readonly Text PrismName = new("chat.prism-name",
            "Vidro da Perspicácia",
            "Glass of Insight");
    }
}
