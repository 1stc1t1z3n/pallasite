using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The way into a copy of a map, and out of it (docs/design/instances.md)</summary>
    public static class Dungeons
    {
        public static readonly Text WrongPlace = new("dungeon.wrong-place",
            "Só podes entrar a partir do mapa da entrada.", "You can only enter from the map of the entrance.");

        public static readonly Text NotLeader = new("dungeon.not-leader",
            "Só o chefe do grupo pode abrir a entrada.", "Only the leader of the party can open the entrance.");

        public static readonly Text Members = new("dungeon.members",
            "Esta entrada pede entre {0} e {1} jogadores.", "This entrance asks for {0} to {1} players.");

        public static readonly Text NotOnline = new("dungeon.not-online",
            "{0} não está no jogo.", "{0} is not in the game.");

        public static readonly Text Level = new("dungeon.level",
            "{0} não tem o nível pedido ({1} a {2}).", "{0} does not have the level asked ({1} to {2}).");

        public static readonly Text TooFar = new("dungeon.too-far",
            "{0} está longe daqui.", "{0} is too far from here.");

        public static readonly Text Busy = new("dungeon.busy",
            "{0} está ocupado (troca, loja, janela aberta ou a viajar).", "{0} is busy (trade, shop, open window or travelling).");

        public static readonly Text Dead = new("dungeon.dead",
            "{0} está morto.", "{0} is dead.");

        public static readonly Text AlreadyIn = new("dungeon.already-in",
            "{0} já tem um lugar noutra cópia.", "{0} has a place in another copy already.");

        public static readonly Text NoFreeCopy = new("dungeon.no-free-copy",
            "Não há nenhuma cópia livre agora. Tenta mais tarde.", "There is no free copy now. Try again later.");

        public static readonly Text TooSoon = new("dungeon.too-soon",
            "Espera {0} segundos antes de abrir outra vez.", "Wait {0} seconds before opening again.");

        public static readonly Text GroundLost = new("dungeon.ground-lost",
            "O que ficar no chão perde-se quando esta cópia fechar.", "What is left on the ground is lost when this copy closes.");

        public static readonly Text Won = new("dungeon.won",
            "Vitória! Sais daqui a {0} segundos.", "Victory! You leave in {0} seconds.");

        public static readonly Text OutOfDeaths = new("dungeon.out-of-deaths",
            "Sem mortes restantes: já não podes recomeçar aqui. Sai pelo guarda.", "No deaths left: you cannot restart here. Leave through the guard.");

        public static readonly Text NextFloor = new("dungeon.next-floor",
            "O piso seguinte começa.", "The next floor begins.");

        public static readonly Text ClosesIn = new("dungeon.closes-in",
            "Esta cópia fecha em {0} segundos.", "This copy closes in {0} seconds.");

        public static readonly Text GuardFar = new("dungeon.guard-far",
            "Aproxima-te do guarda.", "Come closer to the guard.");

        public static readonly Text Fighting = new("dungeon.fighting",
            "Não podes sair em combate. Espera {0} segundos sem combater.", "You cannot leave while fighting. Wait {0} seconds without fighting.");

        public static readonly Text TooManyOpen = new("dungeon.too-many-open",
            "Já tens cópias abertas a mais. Fecha ou espera que acabem.", "You have too many copies open. Close them or wait for them to end.");

        public static readonly Text NotInACopy = new("dungeon.not-in-a-copy",
            "Não estás numa cópia.", "You are not in a copy.");
    }
}
