using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Marriage (docs/design/marriage.md): the Old Lady and the engagement</summary>
    public static class Marriage
    {
        public static readonly Text Closed = new("marriage.closed",
            "Por agora não há noivados.",
            "There are no engagements for now.");

        public static readonly Text WeddingsClosed = new("marriage.weddings-closed",
            "Por agora não há casamentos.",
            "There are no weddings for now.");

        public static readonly Text ChoiceWedding = new("marriage.choice-wedding", "Ir ao casamento", "Go to the wedding");

        public static readonly Text EngagedHello = new("marriage.engaged-hello",
            "O vosso casamento espera.",
            "Your wedding awaits.");

        public static readonly Text ToWedding = new("marriage.to-wedding",
            "Vais para o casamento dentro de 5 segundos.",
            "You leave for the wedding in 5 seconds.");

        public static readonly Text NoHall = new("marriage.no-hall",
            "Não há lugar para mais um casamento agora. Volta mais tarde.",
            "There is no room for another wedding now. Come back later.");

        public static readonly Text NotReady = new("marriage.not-ready",
            "{0} não pode ir agora.",
            "{0} cannot go now.");

        public static readonly Text PlannerHello = new("marriage.planner-hello",
            "Bem-vindos ao casamento.",
            "Welcome to the wedding.");

        public static readonly Text ChoiceMarry = new("marriage.choice-marry", "Casar", "Get married");

        public static readonly Text ChoiceEndWedding = new("marriage.choice-end-wedding", "Terminar o casamento", "End the wedding");

        public static readonly Text MarryQuestion = new("marriage.marry-question",
            "{0} quer casar contigo. Aceitas?",
            "{0} wants to marry you. Do you accept?");

        public static readonly Text WrongName = new("marriage.wrong-name",
            "Esse não é o nome do teu par.",
            "That is not your partner's name.");

        public static readonly Text Married = new("marriage.married",
            "Estás casado com {0}. Felicidades!",
            "You are married to {0}. Congratulations!");

        public static readonly Text WeddingEnds = new("marriage.wedding-ends",
            "O casamento termina dentro de 5 segundos.",
            "The wedding ends in 5 seconds.");

        public static readonly Text WeddingLost = new("marriage.wedding-lost",
            "O casamento não se realizou e o noivado terminou.",
            "The wedding did not happen and the engagement is over.");

        public static readonly Text RingBack = new("marriage.ring-back",
            "O teu anel de noivado foi devolvido.",
            "Your engagement ring was given back.");

        public static readonly Text YangBack = new("marriage.yang-back",
            "O yang do noivado foi devolvido.",
            "The yang of the engagement was given back.");

        public static readonly Text NoRoomForRefund = new("marriage.no-room-for-refund",
            "Há algo por te devolver: fala com a Old Lady quando tiveres espaço e o anel de casamento na mochila.",
            "Something is still owed to you: talk to the Old Lady when you have room and the Wedding Ring in your bag.");

        public static readonly Text ChoiceMusic = new("marriage.choice-music", "Tocar a marcha nupcial", "Play the wedding march");
        public static readonly Text ChoiceStopMusic = new("marriage.choice-stop-music", "Parar a música", "Stop the music");
        public static readonly Text ChoiceNight = new("marriage.choice-night", "Fazer cair a noite", "Let the night fall");
        public static readonly Text ChoiceDay = new("marriage.choice-day", "Trazer o dia", "Bring back the day");
        public static readonly Text ChoiceSnow = new("marriage.choice-snow", "Fazer nevar", "Let it snow");
        public static readonly Text ChoiceStopSnow = new("marriage.choice-stop-snow", "Parar a neve", "Stop the snow");

        public static readonly Text ChoiceAttend = new("marriage.choice-attend", "Assistir a um casamento", "Attend a wedding");

        public static readonly Text HallFull = new("marriage.hall-full", "O salão está cheio.", "The hall is full.");

        public static readonly Text BusyForGift = new("marriage.busy-for-gift",
            "Estás ocupado: se ficares livre no próximo minuto, recebes a lembrança do casamento.",
            "You are busy: be free within a minute and you get the wedding gift.");

        public static readonly Text NoRoomForGift = new("marriage.no-room-for-gift",
            "Não tens espaço para a lembrança do casamento.",
            "You have no room for the wedding gift.");

        public static readonly Text OnlyWatching = new("marriage.only-watching",
            "Ainda só podes assistir.",
            "You may only watch for now.");

        public static readonly Text HallEmpty = new("marriage.hall-empty",
            "O salão ficou vazio e fechou. O noivado mantém-se.",
            "The hall stood empty and closed. You are still engaged.");

        public static readonly Text HallPause = new("marriage.hall-pause",
            "Esperem uns minutos antes de abrir outro salão.",
            "Wait a few minutes before opening another hall.");

        public static readonly Text StillBooked = new("marriage.still-booked",
            "O vosso casamento ainda está marcado. Voltem quando a hora acabar.",
            "Your wedding is still booked. Come back when its hour is over.");
        public static readonly Text OnlyMarried = new("marriage.only-married",
            "Só quem é casado pode usar este item.",
            "Only a married character can wear this item.");

        public static readonly Text Hello = new("marriage.hello",
            "Queres noivar? Os dois têm de estar aqui, com o anel de noivado.",
            "Do you want to get engaged? Both of you must be here, with the engagement ring.");

        public static readonly Text ChoiceEngage = new("marriage.choice-engage", "Quero noivar", "I want to get engaged");

        public static readonly Text ChoiceClose = new("marriage.choice-close", "Fechar", "Close");

        public static readonly Text AskName = new("marriage.ask-name",
            "Escreve o nome de quem queres que seja o teu par.",
            "Type the name of the one you want as your partner.");

        public static readonly Text NoSuchPlayer = new("marriage.no-such-player",
            "{0} não está aqui.",
            "{0} is not here.");

        public static readonly Text Waiting = new("marriage.waiting",
            "Já perguntei a {0}. Espera um momento.",
            "I asked {0}. Wait a moment.");

        public static readonly Text Question = new("marriage.question",
            "{0} quer noivar contigo. Aceitas?",
            "{0} wants to get engaged to you. Do you accept?");

        public static readonly Text Yes = new("marriage.yes", "Sim", "Yes");

        public static readonly Text No = new("marriage.no", "Não", "No");

        public static readonly Text PartnerSaidNo = new("marriage.partner-said-no",
            "{0} não aceitou.",
            "{0} did not accept.");

        public static readonly Text AskedJustNow = new("marriage.asked-just-now",
            "{0} acabou de ser chamado. Espera um pouco.",
            "{0} was just asked. Wait a moment.");

        public static readonly Text ServedAlready = new("marriage.served-already",
            "Só atendo um par de cada vez. Volta daqui a pouco.",
            "I serve one couple at a time. Come back in a moment.");

        public static readonly Text SameCharacter = new("marriage.same-character",
            "Precisas de outra pessoa.",
            "You need somebody else.");

        public static readonly Text NotHere = new("marriage.not-here", "{0} não está aqui.", "{0} is not here.");

        public static readonly Text Dead = new("marriage.dead", "{0} está morto.", "{0} is dead.");

        public static readonly Text Busy = new("marriage.busy", "{0} está ocupado.", "{0} is busy.");

        public static readonly Text TooFar = new("marriage.too-far", "{0} está longe de mais.", "{0} is too far.");

        public static readonly Text Level = new("marriage.level", "{0} precisa do nível {1}.", "{0} needs level {1}.");

        public static readonly Text LevelGap = new("marriage.level-gap",
            "Só noivam pares com até {0} níveis de diferença.",
            "Only couples up to {0} levels apart can get engaged.");

        public static readonly Text Kingdom = new("marriage.kingdom",
            "Têm de ser do mesmo reino.",
            "You must be of the same kingdom.");

        public static readonly Text Sex = new("marriage.sex",
            "Só noivam pares de sexos diferentes.",
            "Only couples of different sexes can get engaged.");

        public static readonly Text AlreadyPaired = new("marriage.already-paired",
            "{0} já tem noivo ou cônjuge.",
            "{0} is already engaged or married.");

        public static readonly Text ChangingKingdom = new("marriage.changing-kingdom",
            "{0} está a mudar de reino.",
            "{0} is changing kingdom.");

        public static readonly Text NoRing = new("marriage.no-ring", "{0} não tem o anel de noivado.", "{0} has no engagement ring.");

        public static readonly Text NoOutfit = new("marriage.no-outfit", "{0} não veste o traje.", "{0} is not wearing the outfit.");

        public static readonly Text NoYang = new("marriage.no-yang", "Faltam {0} yang a {1}.", "{1} needs {0} yang.");

        public static readonly Text NoSpace = new("marriage.no-space",
            "{0} não tem espaço na mochila para o anel.",
            "{0} has no room in the bag for the ring.");

        public static readonly Text Engaged = new("marriage.engaged",
            "Estás noivo de {0}. Parabéns!",
            "You are engaged to {0}. Congratulations!");

        public static readonly Text GuardianHello = new("marriage.guardian-hello",
            "Queres desfazer o par? Só é possível {0} horas depois do casamento.",
            "Do you want to end the pair? It is only possible {0} hours after the wedding.");

        public static readonly Text LovePoints = new("marriage.love-points",
            "Pontos de amor: {0}.",
            "Love points: {0}.");

        public static readonly Text ChoiceTogether = new("marriage.choice-together", "Separar os dois, com os dois aqui", "End it together, both here");

        public static readonly Text ChoiceAlone = new("marriage.choice-alone", "Separar só eu", "End it alone");

        public static readonly Text ChoiceHandIn = new("marriage.choice-hand-in", "Entregar o anel", "Hand in the ring");

        public static readonly Text NotReadYet = new("marriage.not-read-yet",
            "O registo do casamento ainda está a ser lido. Tenta daqui a um momento.",
            "The marriage record is still being read. Try again in a moment.");

        public static readonly Text NoPair = new("marriage.no-pair",
            "Não tens par.",
            "You have no pair.");

        public static readonly Text LeftoverHello = new("marriage.leftover-hello",
            "O teu par já se separou. Entrega o anel, não custa nada.",
            "Your pair has ended it. Hand in the ring, it costs nothing.");

        public static readonly Text RingTaken = new("marriage.ring-taken",
            "Entregaste o anel.",
            "You handed in the ring.");

        public static readonly Text TooSoon = new("marriage.too-soon",
            "Só passadas {0} horas depois do noivado.",
            "Only {0} hours after the engagement.");

        public static readonly Text NoWeddingRing = new("marriage.no-wedding-ring", "{0} não tem o anel de casamento.", "{0} has no wedding ring.");

        public static readonly Text DivorceQuestion = new("marriage.divorce-question",
            "{0} quer separar-se de ti. Custa {1} yang a cada um. Aceitas?",
            "{0} wants to end the pair with you. It costs {1} yang each. Do you accept?");

        public static readonly Text ConfirmAlone = new("marriage.confirm-alone",
            "Separar só tu custa {0} yang e não se desfaz. Queres mesmo?",
            "Ending it alone costs {0} yang and cannot be undone. Do you want to?");

        public static readonly Text Divorced = new("marriage.divorced",
            "Já não tens par.",
            "You no longer have a pair.");

        public static readonly Text DivorcedYou = new("marriage.divorced-you",
            "{0} desfez o par. Entrega o anel ao guardião da aldeia.",
            "{0} ended the pair. Hand in the ring to the village guardian.");

        public static readonly Text RingAway = new("marriage.ring-away",
            "{0} não está aqui neste canal.",
            "{0} is not here on this channel.");

        public static readonly Text RingDead = new("marriage.ring-dead", "Um dos dois está morto.", "One of you is dead.");

        public static readonly Text RingFighting = new("marriage.ring-fighting", "Um dos dois está num duelo ou numa arena.", "One of you is in a duel or an arena.");

        public static readonly Text RingHere = new("marriage.ring-here", "Daqui não se usa o anel.", "The ring cannot be used from here.");

        public static readonly Text RingThere = new("marriage.ring-there", "{0} está num sítio onde o anel não leva.", "{0} is somewhere the ring does not reach.");

        public static readonly Text RingLevel = new("marriage.ring-level", "Para ir para lá precisas do nível {0}.", "To go there you need level {0}.");

        public static readonly Text RingNoMp = new("marriage.ring-no-mp", "Precisas de {0} de mana para usar o anel.", "You need {0} MP to use the ring.");

        public static readonly Text RingNoPlace = new("marriage.ring-no-place", "Não há lugar ao lado de {0}.", "There is no room beside {0}.");

        public static readonly Text NotDone = new("marriage.not-done",
            "Não foi possível noivar agora. Nada foi gasto.",
            "The engagement could not be made now. Nothing was spent.");
    }
}
