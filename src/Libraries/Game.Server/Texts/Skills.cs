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

        public static readonly Text NeedClaws = new("skills.need-claws",
            "Precisas de garras para usar esta habilidade.",
            "You need claws to use this skill.");

        public static readonly Text WardWhich = new("skills.ward-which",
            "Contra que habilidade queres proteção? Só podes escolher uma.",
            "Which skill do you want protection against? You can choose only one.");

        public static readonly Text WardAlready = new("skills.ward-already",
            "Já tens essa passiva.",
            "You already have that passive skill.");

        public static readonly Text WardFirst = new("skills.ward-first",
            "Precisas primeiro da resistência em P.",
            "You need your ward at P first.");

        public static readonly Text WardNoPath = new("skills.ward-no-path",
            "Tens de escolher primeiro um caminho de habilidades.",
            "You have to choose a skill path first.");

        public static readonly Text WardNothingToTrain = new("skills.ward-nothing-to-train",
            "Não tens nenhuma passiva em grão-mestre para treinar.",
            "You have no passive skill at grand master to train.");

        public static readonly Text WardNotReady = new("skills.ward-not-ready",
            "A tua mente ainda não está preparada. Espera antes de voltares a treinar.",
            "Your mind is not ready yet. Wait before training again.");

        public static readonly Text WardAlignment = new("skills.ward-alignment",
            "O teu alinhamento é demasiado baixo para este treino.",
            "Your alignment is too low for this training.");

        public static readonly Text WardTrain = new("skills.ward-train",
            "Treinar {0}? Custa {1} de alinhamento se correr bem, menos se falhar. A pedra gasta-se.",
            "Train {0}? It costs {1} alignment if it works, less if it fails. The stone is used up.");

        public static readonly Text WardTrainFailed = new("skills.ward-train-failed",
            "O treino falhou.",
            "The training failed.");

        public static readonly Text WardNothingToRemove = new("skills.ward-nothing-to-remove",
            "Não tens nenhuma passiva para remover.",
            "You have no passive skill to remove.");

        public static readonly Text WardRemove = new("skills.ward-remove",
            "Remover a resistência e o reforço? Os pontos de habilidade que gastaste neles voltam a ser teus.",
            "Remove the ward and the boost? The skill points you put into them are yours again.");

        public static readonly Text PointsNotNow = new("skills.points-not-now",
            "Agora não é possível mexer nos pontos de habilidade. Tenta daqui a pouco; se continuar, volta a entrar.",
            "Skill points cannot be changed right now. Try again shortly; if it goes on, log in again.");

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
