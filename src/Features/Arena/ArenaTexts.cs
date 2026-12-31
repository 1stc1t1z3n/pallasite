using Pallasite.API;

namespace Pallasite.Features.Arena;

/// <summary>What the players read of the arena queue</summary>
internal static class ArenaTexts
{
    public static readonly Text Usage = new("arena.usage",
        "Arena: /arena 1, /arena 2, /arena leave, /arena yes, /arena no, /arena top, /arena me.",
        "Arena: /arena 1, /arena 2, /arena leave, /arena yes, /arena no, /arena top, /arena me.");

    public static readonly Text Closed = new("arena.closed",
        "A arena está fechada. Abre {0}.", "The arena is closed. It opens {0}.");

    // the {0} of Closed: when it opens
    public static readonly Text Today = new("arena.opens.today", "hoje às {0}", "today at {0}");
    public static readonly Text Monday = new("arena.opens.monday", "na segunda às {0}", "Monday at {0}");
    public static readonly Text Tuesday = new("arena.opens.tuesday", "na terça às {0}", "Tuesday at {0}");
    public static readonly Text Wednesday = new("arena.opens.wednesday", "na quarta às {0}", "Wednesday at {0}");
    public static readonly Text Thursday = new("arena.opens.thursday", "na quinta às {0}", "Thursday at {0}");
    public static readonly Text Friday = new("arena.opens.friday", "na sexta às {0}", "Friday at {0}");
    public static readonly Text Saturday = new("arena.opens.saturday", "no sábado às {0}", "Saturday at {0}");
    public static readonly Text Sunday = new("arena.opens.sunday", "no domingo às {0}", "Sunday at {0}");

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

    public static readonly Text LeftEarly = new("arena.left-early",
        "Saíste antes de o combate começar: espera {0} minuto(s) para voltares a entrar.",
        "You left before the match began: wait {0} minute(s) before entering again.");

    public static readonly Text LeftEarlyWait = new("arena.left-early-wait",
        "Saíste de um combate antes de começar: espera {0} minuto(s) para voltares a entrar.",
        "You left a match before it began: wait {0} minute(s) before entering again.");

    public static readonly Text OpponentLeft = new("arena.opponent-left",
        "O combate acabou antes de começar e não conta pontos. Voltaste ao início da fila.",
        "The match ended before it began and moves no points. You are back at the head of the queue.");

    public static readonly Text GaveUpAfterResult = new("arena.gave-up-after-result",
        "Saíste do combate.", "You left the match.");

    public static readonly Text SeasonClosed = new("arena.season-closed",
        "A época ainda não abriu: os combates não contam pontos.", "The season has not opened: matches count no points.");

    public static readonly Text Line = new("arena.line", "{0}", "{0}");

    public static readonly Text TopHeader = new("arena.top", "Arena, {0} contra {0}, escalão {1}:", "Arena, {0} against {0}, ranking {1}:");

    public static readonly Text TopEmpty = new("arena.top-empty", "Ainda ninguém está na lista.", "Nobody is on the list yet.");

    public static readonly Text MeHeader = new("arena.me", "Os teus pontos (escalão {0}):", "Your points (ranking {0}):");

    public static readonly Text Mode = new("arena.mode", "{0} contra {0}", "{0} against {0}");

    public static readonly Text MeLine = new("arena.me-line", "{0}: {1} pontos, {2}", "{0}: {1} points, {2}");

    public static readonly Text Record = new("arena.record", "{0} vitórias, {1} derrotas", "{0} wins, {1} losses");

    public static readonly Text NoMatchesYet = new("arena.no-matches", "Sem combates", "No matches yet");

    public static readonly Text Halted = new("arena.halted",
        "A arena fechou. Fala com a equipa.",
        "The arena has closed. Tell the staff.");

    public static readonly Text NotQueued = new("arena.not-queued",
        "Não estás na fila da arena.", "You are not in the arena queue.");

    public static readonly Text Called = new("arena.called",
        "Arena: adversário {0}. Tens {1} segundos para aceitar ou recusar.",
        "Arena: opponent {0}. You have {1} seconds to accept or refuse.");

    public static readonly Text Full = new("arena.full",
        "A fila da arena está cheia. Tenta daqui a pouco.", "The arena queue is full. Try again in a moment.");

    public static readonly Text Warrior = new("arena.class.warrior", "Guerreiro", "Warrior");
    public static readonly Text Ninja = new("arena.class.ninja", "Ninja", "Ninja");
    public static readonly Text Sura = new("arena.class.sura", "Sura", "Sura");
    public static readonly Text Shaman = new("arena.class.shaman", "Xamã", "Shaman");
    public static readonly Text Lycan = new("arena.class.lycan", "Lycan", "Lycan");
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
        "Saíste da fila da arena: estiveste demasiado tempo ocupado.",
        "You left the arena queue: you were busy for too long.");

    public static readonly Text CannotStart = new("arena.cannot-start",
        "Não podes entrar no combate agora. Saíste da fila.", "You cannot enter the match now. You left the queue.");

    public static readonly Text Nobody = new("arena.nobody",
        "Não há nenhum desafio à espera de resposta.", "There is no challenge waiting for an answer.");
}
