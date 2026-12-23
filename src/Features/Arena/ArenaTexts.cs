using Pallasite.API;

namespace Pallasite.Features.Arena;

/// <summary>What the players read of the arena queue</summary>
internal static class ArenaTexts
{
    public static readonly Text Usage = new("arena.usage",
        "Arena: /arena 1 (um contra um), /arena 2 (dois contra dois, com o teu grupo de dois), /arena leave, /arena yes, /arena no.",
        "Arena: /arena 1 (one against one), /arena 2 (two against two, with your party of two), /arena leave, /arena yes, /arena no.");

    public static readonly Text Closed = new("arena.closed",
        "A arena está fechada. Abre {0}.", "The arena is closed. It opens {0}.");

    public static readonly Text ClosedNow = new("arena.closed-now",
        "A arena fechou: saíste da fila.", "The arena has closed: you left the queue.");

    public static readonly Text TooLow = new("arena.too-low",
        "A arena é para o nível {0} ou mais.", "The arena is for level {0} and above.");

    public static readonly Text AlreadyIn = new("arena.already-in",
        "Já estás na fila da arena.", "You are already in the arena queue.");

    public static readonly Text NeedPair = new("arena.need-pair",
        "Dois contra dois é com um grupo de exatamente dois jogadores, e é o líder que entra.",
        "Two against two is for a party of exactly two players, and the leader enters.");

    public static readonly Text Wait = new("arena.wait",
        "Não respondeste ao desafio: espera {0} minuto(s) para voltares a entrar.",
        "You did not answer the challenge: wait {0} minute(s) before entering again.");

    public static readonly Text Entered = new("arena.entered",
        "Entraste na fila da arena ({0} contra {0}).", "You joined the arena queue ({0} against {0}).");

    public static readonly Text Left = new("arena.left",
        "Saíste da fila da arena.", "You left the arena queue.");

    public static readonly Text GaveUp = new("arena.gave-up",
        "Desististe do combate: conta como derrota.", "You gave up the match: it counts as a defeat.");

    public static readonly Text NotQueued = new("arena.not-queued",
        "Não estás na fila da arena.", "You are not in the arena queue.");

    public static readonly Text Called = new("arena.called",
        "Arena: adversário {0}. Tens {1} segundos: /arena yes ou /arena no. O nome aparece quando o combate começar.",
        "Arena: opponent {0}. You have {1} seconds: /arena yes or /arena no. The name shows when the match begins.");

    public static readonly Text Full = new("arena.full",
        "A fila da arena está cheia. Tenta daqui a pouco.", "The arena queue is full. Try again in a moment.");

    public static readonly Text Warrior = new("arena.class.warrior", "Guerreiro", "Warrior");
    public static readonly Text Ninja = new("arena.class.ninja", "Ninja", "Ninja");
    public static readonly Text Sura = new("arena.class.sura", "Sura", "Sura");
    public static readonly Text Shaman = new("arena.class.shaman", "Xamã", "Shaman");
    public static readonly Text Fighter = new("arena.fighter", "{0} nível {1}", "level {1} {0}");

    public static readonly Text NoPoints = new("arena.no-points",
        "Este combate não conta pontos (o adversário é de outro escalão).",
        "This match moves no points (the opponent is of the other ranking).");

    public static readonly Text Answered = new("arena.answered",
        "À espera dos outros...", "Waiting for the others...");

    public static readonly Text Refused = new("arena.refused",
        "Alguém não aceitou. Voltas à fila.", "Somebody did not accept. You are back in the queue.");

    public static readonly Text Cancelled = new("arena.cancelled",
        "A arena não pôde começar agora. Continuas na fila.", "The arena could not start now. You stay in the queue.");

    public static readonly Text Dropped = new("arena.dropped",
        "Saíste da fila da arena porque estás ocupado há demasiado tempo.",
        "You left the arena queue: you have been busy for too long.");

    public static readonly Text CannotStart = new("arena.cannot-start",
        "Não podes entrar no combate agora. Saíste da fila.", "You cannot enter the match now. You left the queue.");

    public static readonly Text Nobody = new("arena.nobody",
        "Não há nenhum desafio à espera de resposta.", "There is no challenge waiting for an answer.");
}
