using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    public static class NameChange
    {
        public static readonly Text Marked = new("name-change.marked",
            "Sai para o ecrã de personagens e escolhe o novo nome.",
            "Log out to the character screen and choose your new name.");

        public static readonly Text Waiting = new("name-change.waiting",
            "Esta personagem já está à espera de um novo nome.",
            "This character is already waiting for a new name.");

        public static readonly Text TooSoon = new("name-change.too-soon",
            "Só podes voltar a mudar de nome daqui a {0} dia(s).",
            "You can change your name again in {0} day(s).");
    }
}
