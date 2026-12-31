using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The quiz event (docs/design/events/quiz-event.md)</summary>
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
            "Usa /quiz open, close, question, skip, prize, confirm, end, stop ou status.",
            "Use /quiz open, close, question, skip, prize, confirm, end, stop or status.");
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
        public static readonly Text TenSeconds = new("quiz.ten-seconds", "Faltam 10 segundos.", "10 seconds left.");
        public static readonly Text Skipped = new("quiz.skipped", "A pergunta foi anulada.", "The question was skipped.");
        public static readonly Text Answer = new("quiz.answer", "Resposta certa: {0}. Continuam em jogo: {1}.", "Right answer: {0}. Still in: {1}.");
        public static readonly Text NeedsAPlayer = new("quiz.needs-a-player",
            "As perguntas só podem ser feitas por quem está no jogo.", "Questions can only be asked from inside the game.");
        public static readonly Text EndsSoon = new("quiz.ends-soon", "O quiz termina em 5 segundos.", "The quiz ends in 5 seconds.");
        public static readonly Text Ending = new("quiz.ending", "O quiz está a terminar.", "The quiz is ending.");
        public static readonly Text NoJudged = new("quiz.no-judged",
            "Ainda não foi avaliada nenhuma pergunta.", "No question has been judged yet.");
        public static readonly Text NoSuchItem = new("quiz.no-such-item", "Esse item não existe.", "There is no such item.");
        public static readonly Text BadCount = new("quiz.bad-count", "A quantidade vai de 1 a {0}.", "The count goes from 1 to {0}.");
        public static readonly Text NoWinners = new("quiz.no-winners", "Ninguém tem prémio a receber.", "Nobody is due a prize.");
        public static readonly Text Offer = new("quiz.offer",
            "Prémio: {0} para cada um. Vencedores: {1}. Total: {2}. Falta confirmar.",
            "Prize: {0} for each. Winners: {1}. Total: {2}. Not given until confirmed.");
        public static readonly Text NothingToConfirm = new("quiz.nothing-to-confirm", "Não há prémio para confirmar.", "There is no prize to confirm.");
        public static readonly Text Given = new("quiz.given",
            "Prémios entregues: {0}. Por entregar: {1}.", "Prizes given: {0}. Not given: {1}.");
        public static readonly Text NotYourOffer = new("quiz.not-your-offer",
            "Esse prémio foi proposto por outra pessoa: só ela o confirma.", "That prize was offered by somebody else: only they confirm it.");
        public static readonly Text OfferReplaced = new("quiz.offer-replaced",
            "A tua proposta de prémio foi substituída por outra.", "Your prize offer was replaced by another.");
        public static readonly Text PrizeNotNow = new("quiz.prize-not-now",
            "Não foi possível entregar o teu prémio do quiz agora; avisa a equipa.", "Your quiz prize could not be given now; tell the staff.");
        public static readonly Text ConfirmAgain = new("quiz.confirm-again",
            "Podes confirmar outra vez para quem falta.", "You can confirm again for who is left.");
        public static readonly Text PrizeWon = new("quiz.prize-won", "Recebeste o prémio do quiz.", "You got the quiz prize.");
        public static readonly Text PrizeNoRoom = new("quiz.prize-no-room",
            "O prémio do quiz não pôde ser entregue: liberta espaço no inventário e avisa a equipa.",
            "The quiz prize could not be given: make room in your bag and tell the staff.");
        public static readonly Text NotHere = new("quiz.not-here", "Não podes fazer isso no quiz.", "You cannot do that in the quiz.");
    }
}
