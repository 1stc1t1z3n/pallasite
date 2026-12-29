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

        public static readonly Text StatusWhileTransformed = new("commands.status-while-transformed",
            "Não podes mudar os teus pontos de estado enquanto estás transformado.",
            "You cannot change your status points while transformed.");

        public static readonly Text EmoteNeedsTarget = new("commands.emote-needs-target",
            "Esta emoção precisa de um alvo.",
            "This emote needs a target.");

        public static readonly Text Quitting = new("commands.quitting",
            "A sair do jogo. Aguarda um momento.",
            "Leaving the game. Please wait.");

        public static readonly Text LoggingOut = new("commands.logging-out",
            "A terminar a sessão. Aguarda um momento.",
            "Logging out. Please wait.");

        public static readonly Text ToCharacterSelect = new("commands.to-character-select",
            "A voltar à escolha de personagem. Aguarda um momento.",
            "Going back to character selection. Please wait.");

        public static readonly Text LeavingIn = new("commands.leaving-in",
            "Sais dentro de {0} s.",
            "Leaving in {0} s.");

        public static readonly Text LeaveCancelled = new("commands.leave-cancelled",
            "Saída cancelada.",
            "Leaving cancelled.");

        public static readonly Text LeaveCancelledByHit = new("commands.leave-cancelled-by-hit",
            "A luta cancelou a saída.",
            "The fight cancelled your leaving.");

        public static readonly Text LeaveBusy = new("commands.leave-busy",
            "Não podes sair com uma troca, uma loja, o armazém, um fabrico ou uma melhoria em curso.",
            "You cannot leave with a trade, a shop, the storage, a craft or an upgrade under way.");

        public static readonly Text LeaveAfterWindow = new("commands.leave-after-window",
            "Acabaste de fechar uma janela. Podes sair daqui a {0} s.",
            "You have just closed a window. You can leave in {0} s.");

        public static readonly Text SkillGroupLevel = new("commands.skill-group-level",
            "Tens de chegar ao nível {0} para escolheres o teu caminho de habilidades.",
            "You must reach level {0} to choose a skill path.");

        public static readonly Text SkillGroupChosen = new("commands.skill-group-chosen",
            "Já escolheste o teu caminho de habilidades. Não pode ser mudado.",
            "You have already chosen your skill path. It cannot be changed.");

        public static readonly Text SkillGroupNotOffered = new("commands.skill-group-not-offered",
            "Ninguém te está a oferecer a escolha do caminho agora.",
            "Nobody is offering you the choice of a path right now.");

        public static readonly Text SkillGroupUsage = new("commands.skill-group-usage",
            "Grupo inválido. Escolhe o Grupo 1 ou o Grupo 2.",
            "Invalid group. Pick Group 1 or Group 2.");

        public static readonly Text SkillGroupDone = new("commands.skill-group-done",
            "Caminho escolhido! Abre a janela de Habilidades e começa a subir as tuas habilidades.",
            "Skill path chosen! Open the Skills window and start levelling up your skills.");

        public static readonly Text CostumeHeader = new("commands.costume-header",
            "Trajes vestidos:",
            "Costumes worn:");

        public static readonly Text CostumeBody = new("commands.costume-body",
            "  Corpo: {0}",
            "  Body: {0}");

        public static readonly Text CostumeHair = new("commands.costume-hair",
            "  Cabelo: {0}",
            "  Hair: {0}");

        public static readonly Text CostumeWeapon = new("commands.costume-weapon",
            "  Arma: {0}",
            "  Weapon: {0}");
    }
}
