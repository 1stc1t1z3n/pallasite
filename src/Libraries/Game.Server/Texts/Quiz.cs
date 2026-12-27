using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The quiz event (docs/design/quiz-event.md)</summary>
    public static class Quiz
    {
        public static readonly Text Off = new("quiz.off", "Este servidor não tem quiz.", "This server has no quiz.");
        public static readonly Text Opened = new("quiz.opened",
            "O quiz abriu. Fala com quem leva ao quiz para entrares.",
            "The quiz is open. Talk to the quiz keeper to enter.");
        public static readonly Text EntryClosed = new("quiz.entry-closed",
            "As entradas do quiz fecharam. Quem chegar agora só assiste.",
            "Entry to the quiz is closed. Who comes now only watches.");
        public static readonly Text EntryClosedAlready = new("quiz.entry-closed-already", "As entradas já estão fechadas.", "Entry is closed already.");
        public static readonly Text Over = new("quiz.over", "O quiz terminou.", "The quiz is over.");
        public static readonly Text Status = new("quiz.status",
            "Quiz: entradas {0}; jogadores {1}; a assistir {2}.",
            "Quiz: entry {0}; players {1}; watching {2}.");
        public static readonly Text EntryIsOpen = new("quiz.entry-is-open", "abertas", "open");
        public static readonly Text EntryIsClosed = new("quiz.entry-is-closed", "fechadas", "closed");
        public static readonly Text NotOpen = new("quiz.not-open", "Não há nenhum quiz aberto.", "No quiz is open.");
        public static readonly Text AlreadyOpen = new("quiz.already-open", "Já há um quiz aberto.", "A quiz is open already.");
        public static readonly Text NoHall = new("quiz.no-hall", "Não foi possível abrir a sala do quiz.", "The quiz hall could not be opened.");
        public static readonly Text Usage = new("quiz.usage", 
            "Usa /quiz open, close, question, skip, stop ou status.", "Use /quiz open, close, question, skip, stop or status.");
        public static readonly Text Hello = new("quiz.hello", "O quiz está aberto. Queres entrar?", "The quiz is open. Do you want to go in?");
        public static readonly Text Watch = new("quiz.watch", "As entradas fecharam. Queres ir assistir?", "Entry is closed. Do you want to go and watch?");
        public static readonly Text Go = new("quiz.go", "Entrar", "Go in");
        public static readonly Text Leave = new("quiz.leave", "Fechar", "Close");
        public static readonly Text Full = new("quiz.full", "A sala do quiz está cheia.", "The quiz hall is full.");
        public static readonly Text NotNow = new("quiz.not-now", "Agora não podes viajar.", "You cannot travel right now.");
        public static readonly Text EntryStillOpen = new("quiz.entry-still-open",
            "Fecha primeiro as entradas.", "Close the entry first.");
        public static readonly Text QuestionRunning = new("quiz.question-running", "Há uma pergunta a decorrer.", "A question is running.");
        public static readonly Text NoQuestion = new("quiz.no-question", "Não há nenhuma pergunta para anular.", "There is no question to skip.");
        public static readonly Text NoMoreQuestions = new("quiz.no-more-questions", "Já não há perguntas por fazer.", "There are no questions left.");
        public static readonly Text TenSeconds = new("quiz.ten-seconds", "Faltam dez segundos.", "Ten seconds left.");
        public static readonly Text Skipped = new("quiz.skipped", "A pergunta foi anulada.", "The question was skipped.");
        public static readonly Text NotHere = new("quiz.not-here", "Não podes fazer isso no quiz.", "You cannot do that in the quiz.");
    }
}
