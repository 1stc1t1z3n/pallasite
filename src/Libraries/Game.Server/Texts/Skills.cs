using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Skills, skill books and the choice of the skill group</summary>
    public static class Skills
    {
        public static readonly Text Forgot = new("skills.forgot",
            "Esqueceste um ponto de {0}. O ponto voltou a ser teu.",
            "You forgot one point of {0}. The point is yours again.");

        public static readonly Text ForgetNothing = new("skills.forget-nothing",
            "Não tens a habilidade deste livro, por isso o livro não foi gasto.",
            "You do not have the skill of this book, so the book was not used up.");

        public static readonly Text ForgetMaster = new("skills.forget-master",
            "Esta habilidade já é de Mestre: o livro não a faz esquecer e não foi gasto.",
            "This skill is already a Master one: the book cannot make you forget it and was not used up.");

        public static readonly Text OwnLanguage = new("skills.own-language",
            "Já falas a língua do teu reino.",
            "You already speak your kingdom's language.");

        public static readonly Text CannotLearn = new("skills.cannot-learn",
            "Não podes aprender esta habilidade.",
            "You cannot learn this skill.");

        public static readonly Text PreviousFirst = new("skills.previous-first",
            "Primeiro tens de aprender a habilidade anterior.",
            "You have to learn the previous skill first.");

        public static readonly Text NotEnoughExperience = new("skills.not-enough-experience",
            "Não tens experiência suficiente.",
            "You do not have enough experience.");

        /// <summary>{0}: seconds left</summary>
        public static readonly Text BookTooSoon = new("skills.book-too-soon",
            "Ainda não podes ler este livro de habilidade. Espera {0} segundos.",
            "You cannot read this skill book yet. Wait {0} seconds.");

        public static readonly Text ScrollSkipsWait = new("skills.scroll-skips-wait",
            "O pergaminho deixa-te ler o livro sem esperar.",
            "The scroll lets you read the book without waiting.");

        public static readonly Text Learned = new("skills.learned",
            "Aprendeste a habilidade.",
            "You learned the skill.");

        /// <summary>{0}: books still needed</summary>
        public static readonly Text BookRead = new("skills.book-read",
            "Leste o livro de habilidade. Faltam {0} livros.",
            "You read the skill book. {0} more books to go.");

        public static readonly Text ResetWhich = new("skills.reset-which",
            "Que habilidade queres esquecer? Os pontos dela voltam para ti, no máximo 17.",
            "Which skill do you want to forget? Its points come back to you, 17 at most.");

        public static readonly Text ResetSure = new("skills.reset-sure",
            "Esquecer {0}? O que aprendeste com livros perde-se.",
            "Forget {0}? What you learned from books is lost.");

        public static readonly Text ResetForGood = new("skills.reset-for-good",
            "Isto não pode ser desfeito. Continuar?",
            "This cannot be undone. Go on?");

        public static readonly Text ResetYes = new("skills.reset-yes", "Sim, esquecer", "Yes, forget it");

        public static readonly Text NothingToReset = new("skills.nothing-to-reset",
            "Não tens nenhuma habilidade de classe para esquecer: nada foi gasto.",
            "You have no class skill to forget: nothing was used up.");

        public static readonly Text BookFailed = new("skills.book-failed",
            "Não conseguiste ler o livro de habilidade.",
            "You failed to read the skill book.");

        public static readonly Text WrongBookGrade = new("skills.wrong-book-grade",
            "Este livro não serve para o teu grau nesta habilidade.",
            "This book is not for your grade in this skill.");

        /// <summary>{0}: the level needed</summary>
        public static readonly Text BookNeedsLevel = new("skills.book-needs-level",
            "Só podes ler este livro a partir do nível {0}.",
            "You can only read this book from level {0}.");

        public static readonly Text ChooseGroup = new("skills.choose-group",
            "Já podes escolher o teu caminho de habilidades! Abre a janela de Habilidades e escolhe o Grupo 1 ou o Grupo 2.",
            "You can now choose your skill path! Open the Skills window and pick Group 1 or Group 2.");
    }
}
