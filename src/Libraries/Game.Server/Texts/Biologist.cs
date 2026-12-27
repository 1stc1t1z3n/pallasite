using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The Biologist (docs/design/biologist.md). Our own words; none names a command</summary>
    public static class Biologist
    {
        public static readonly Text Name = new("biologist.name", "Biólogo", "Biologist");

        public static readonly Text Offer = new("biologist.offer",
            "Passo {0}: traz-me {1} x {2}. Entrega-me uma de cada vez: tenho de examinar cada peça e algumas estão estragadas. Aceitas?",
            "Step {0}: bring me {1} x {2}. Hand them in one at a time: I have to examine each piece, and some are spoiled. Do you accept?");

        public static readonly Text Accept = new("biologist.accept", "Aceito", "I accept");
        public static readonly Text NotNow = new("biologist.not-now", "Agora não", "Not now");
        public static readonly Text Close = new("biologist.close", "Fechar", "Close");

        public static readonly Text Started = new("biologist.started",
            "Passo {0} aberto: entrega ao Biólogo {1} x {2}, uma de cada vez.",
            "Step {0} is open: hand the Biologist {1} x {2}, one at a time.");

        public static readonly Text NeedLevel = new("biologist.need-level", "Volta quando fores nível {0}.", "Come back when you reach level {0}.");

        public static readonly Text Status = new("biologist.status",
            "Passo {0}: {1}. Peças aceites: {2} de {3}.",
            "Step {0}: {1}. Pieces accepted: {2} of {3}.");

        public static readonly Text StatusReady = new("biologist.status-ready", "Podes entregar a próxima peça agora.", "You can hand in the next piece now.");

        public static readonly Text StatusWait = new("biologist.status-wait",
            "Podes entregar a próxima peça daqui a {0} h {1} min.",
            "You can hand in the next piece in {0} h {1} min.");

        public static readonly Text StatusBoost = new("biologist.status-boost",
            "O elixir está ativo: a próxima peça tem mais hipóteses de ser aceite.",
            "The elixir is active: the next piece is more likely to be accepted.");

        public static readonly Text StatusStone = new("biologist.status-stone",
            "Tenho todas as peças. Falta-me: {0}.",
            "I have all the pieces. I still need: {0}.");

        public static readonly Text AllDone = new("biologist.all-done",
            "Já fizeste tudo o que eu tinha para te pedir. Obrigado.",
            "You have done everything I had to ask of you. Thank you.");

        public static readonly Text NothingAsked = new("biologist.nothing-asked", "Ainda não te pedi nada. Fala comigo primeiro.", "I have not asked you for anything yet. Talk to me first.");

        public static readonly Text NotThis = new("biologist.not-this", "Isto não me serve agora. Procuro: {0}.", "I cannot use this now. I am looking for: {0}.");

        public static readonly Text TooEarly = new("biologist.too-early",
            "Ainda estou a examinar a última. A peça não foi aceite: volta daqui a {0} h {1} min.",
            "I am still examining the last one. The piece was not taken: come back in {0} h {1} min.");

        public static readonly Text Accepted = new("biologist.accepted",
            "Aceite! Peças aceites: {0} de {1}. Volta daqui a {2} h {3} min.",
            "Accepted! Pieces accepted: {0} of {1}. Come back in {2} h {3} min.");

        public static readonly Text AcceptedLast = new("biologist.accepted-last",
            "Aceite! Tenho todas as peças ({0}). Agora traz-me: {1}.",
            "Accepted! I have all the pieces ({0}). Now bring me: {1}.");

        public static readonly Text Spoiled = new("biologist.spoiled",
            "Esta peça estava estragada e perdeu-se. Peças aceites: {0} de {1}. Volta daqui a {2} h {3} min.",
            "This piece was spoiled and is lost. Pieces accepted: {0} of {1}. Come back in {2} h {3} min.");

        public static readonly Text ElixirDrunk = new("biologist.elixir-drunk",
            "Bebeste o elixir: a próxima peça tem mais hipóteses de ser aceite.",
            "You drank the elixir: the next piece is more likely to be accepted.");

        public static readonly Text ElixirNotYet = new("biologist.elixir-not-yet",
            "O elixir só serve quando já podes entregar uma peça. Volta daqui a {0} h {1} min.",
            "The elixir only helps when you can hand in a piece. Come back in {0} h {1} min.");

        public static readonly Text ElixirAlready = new("biologist.elixir-already", "Já tens um elixir ativo.", "You already have an active elixir.");

        public static readonly Text ElixirNoPieces = new("biologist.elixir-no-pieces", "O elixir ajuda só com as peças, e já tenho todas.", "The elixir only helps with the pieces, and I have them all.");

        public static readonly Text PiecesFirst = new("biologist.pieces-first",
            "Primeiro as peças: aceites {0} de {1}.",
            "The pieces first: accepted {0} of {1}.");

        public static readonly Text PiecesDone = new("biologist.pieces-done", "Já tenho todas as peças. Falta-me: {0}.", "I already have all the pieces. I still need: {0}.");

        public static readonly Text PickBonus = new("biologist.pick-bonus", "Escolhe o bónus permanente:", "Choose your lasting bonus:");

        public static readonly Text StepDone = new("biologist.step-done", "Passo {0} concluído! O bónus é teu para sempre: {1}.", "Step {0} complete! The bonus is yours for good: {1}.");

        public static readonly Text StepDoneNoBonus = new("biologist.step-done-no-bonus", "Passo {0} concluído!", "Step {0} complete!");

        public static readonly Text NextStep = new("biologist.next-step", "Fala com o Biólogo para o passo seguinte.", "Talk to the Biologist for the next step.");

        public static readonly Text NoRoom = new("biologist.no-room",
            "Não tens espaço na mochila para o prémio. Faz espaço e volta a entregar.",
            "You have no room in your bag for the prize. Make room and hand it in again.");

        public static readonly Text Busy = new("biologist.busy", "Espera: ainda estou a tratar do último pedido.", "Wait: I am still dealing with the last request.");

        public static readonly Text Cancelled = new("biologist.cancelled", "Está bem. Nada foi levado.", "Very well. Nothing was taken.");
    }
}
