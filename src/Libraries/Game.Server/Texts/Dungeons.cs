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

        public static readonly Text MemberWhy = new("dungeon.member-why", "{0}: {1}", "{0}: {1}");

        public static readonly Text Busy = new("dungeon.busy",
            "{0} está ocupado (troca, loja, janela aberta ou a viajar).", "{0} is busy (trade, shop, open window or travelling).");

        public static readonly Text Dead = new("dungeon.dead",
            "{0} está morto.", "{0} is dead.");

        public static readonly Text AlreadyIn = new("dungeon.already-in",
            "{0} já tem um lugar noutra cópia.", "{0} has a place in another copy already.");

        public static readonly Text Door = new("dungeon.door",
            "Entra-se em {0} falando com {1}, em ({2:D}, {3:D}).", "{0} is entered by talking to {1}, at ({2:D}, {3:D}).");

        public static readonly Text NoFreeCopy = new("dungeon.no-free-copy",
            "Não há nenhuma cópia livre agora. Tenta mais tarde.", "There is no free copy now. Try again later.");

        public static readonly Text ServerBusy = new("dungeon.server-busy",
            "O servidor está cheio. Tenta outra vez daqui a pouco.", "The server is busy. Try again soon.");

        public static readonly Text ServerFilling = new("dungeon.server-filling",
            "Dungeons quase cheias: {0} de {1} monstros ocupados.", "Dungeons almost full: {0} of {1} monsters taken.");

        public static readonly Text StoneStands = new("dungeon.stone-stands",
            "Parte a pedra: o grupo de quem der o último golpe sobe.", "Break the stone: the group of the last blow goes up.");

        public static readonly Text StoneBackIn = new("dungeon.stone-back-in",
            "A pedra volta dentro de {0} min.", "The stone is back in {0} min.");

        public static readonly Text StoneSooner = new("dungeon.stone-sooner",
            "A pedra volta dentro de {0} segundos.", "The stone is back in {0} seconds.");

        public static readonly Text StoneRising = new("dungeon.stone-rising",
            "O vosso grupo sobe dentro de {0} segundos.", "Your group goes up in {0} seconds.");

        public static readonly Text StoneStandsAll = new("dungeon.stone-stands-all",
            "Parte a pedra: sobe quem estiver no andar.", "Break the stone: everybody on the floor goes up.");

        public static readonly Text StoneRisingAll = new("dungeon.stone-rising-all",
            "A pedra caiu: quem estiver no andar sobe dentro de {0} segundos.", "The stone fell: who is on the floor goes up in {0} seconds.");

        public static readonly Text StoneFull = new("dungeon.stone-full",
            "A torre levou {0} jogadores e não cabem mais. Ficas neste andar.", "The tower took {0} players and holds no more. You stay on this floor.");

        public static readonly Text TooSoon = new("dungeon.too-soon",
            "Espera {0} segundos antes de abrir outra vez.", "Wait {0} seconds before opening again.");

        public static readonly Text Shut = new("dungeon.shut",
            "A dungeon está fechada. Volta a tentar daqui a {0} min.", "The dungeon is shut. Try again in {0} min.");

        public static readonly Text GroundLost = new("dungeon.ground-lost",
            "O que ficar no chão perde-se quando esta cópia fechar.", "What is left on the ground is lost when this copy closes.");

        public static readonly Text Won = new("dungeon.won",
            "Vitória! Sais daqui a {0} segundos.", "Victory! You leave in {0} seconds.");

        public static readonly Text OutOfDeaths = new("dungeon.out-of-deaths",
            "Foi a tua última morte nesta dungeon. Escolhe \"Recomeçar na cidade\" para sair.",
            "That was your last death in this dungeon. Choose \"Restart in the city\" to leave.");

        public static readonly Text DeathsLeft = new("dungeon.deaths-left",
            "Recomeços restantes nesta dungeon: {0}.", "Restarts left in this dungeon: {0}.");

        public static readonly Text NoRestartHere = new("dungeon.no-restart-here",
            "Já não tens recomeços nesta dungeon: não podes recomeçar aqui. Escolhe \"Recomeçar na cidade\".",
            "You have no restarts left in this dungeon, so you cannot restart here. Choose \"Restart in the city\".");

        public static readonly Text PrizeNotEnough = new("dungeon.prize-not-enough",
            "Sem prémio nem experiência da vitória: só participaste em {0} das {1} fases, e eram precisas {2}.",
            "No prize and no experience from the win: you only took part in {0} of the {1} phases, and {2} were needed.");

        public static readonly Text PrizeExperience = new("dungeon.prize-experience",
            "Ganhaste {0} de experiência.", "You gained {0} experience.");

        public static readonly Text MemberLeft = new("dungeon.member-left",
            "{0} saiu da dungeon e não pode voltar.", "{0} left the dungeon and cannot come back.");

        public static readonly Text MemberTaken = new("dungeon.member-taken",
            "{0} foi levado para outro sítio.", "{0} was taken somewhere else.");

        public static readonly Text MemberLost = new("dungeon.member-lost",
            "{0} perdeu a ligação.", "{0} lost the connection.");

        public static readonly Text MemberBack = new("dungeon.member-back",
            "{0} voltou.", "{0} is back.");

        public static readonly Text NextFloor = new("dungeon.next-floor",
            "O andar seguinte começa.", "The next floor begins.");

        public static readonly Text PhaseClock = new("dungeon.phase-clock",
            "Tempo para este andar: {0} min.", "Time for this floor: {0} min.");

        public static readonly Text PhaseLeft = new("dungeon.phase-left",
            "Faltam {0} min neste andar.", "{0} min left on this floor.");

        public static readonly Text PhaseLost = new("dungeon.phase-lost",
            "O tempo acabou. A dungeon foi perdida.", "Time is up. The dungeon is lost.");

        public static readonly Text KeyEnough = new("dungeon.key-enough",
            "Não podes levar mais destes.", "You cannot carry more of these.");

        public static readonly Text KeyStays = new("dungeon.key-stays",
            "Este item não muda de lugar no inventário.", "This item does not change its place in the bag.");

        public static readonly Text OtherKey = new("dungeon.other-key",
            "Isto pede outra chave.", "This asks for another key.");

        public static readonly Text FalseKey = new("dungeon.false-key",
            "A chave era falsa.", "The key was a false one.");

        public static readonly Text SealsClosed = new("dungeon.seals-closed",
            "{0} de {1}.", "{0} of {1}.");

        public static readonly Text Empty = new("dungeon.key-empty",
            "Está vazio.", "It is empty.");

        public static readonly Text ItemNotFree = new("dungeon.item-not-free",
            "Esse item está em uso: tem de estar livre no inventário.", "That item is in use: it has to be free in the bag.");

        public static readonly Text GroupInside = new("dungeon.group-inside",
            "O teu grupo já tem esta dungeon aberta.", "Your group already has this dungeon open.");

        public static readonly Text CopyLeft = new("dungeon.copy-left",
            "Faltam {0} min nesta cópia.", "{0} min left in this copy.");

        public static readonly Text ClosesIn = new("dungeon.closes-in",
            "Esta cópia fecha em {0} segundos.", "This copy closes in {0} seconds.");

        public static readonly Text EnterChoice = new("dungeon.enter-choice",
            "Entrar na dungeon", "Enter the dungeon");

        public static readonly Text GuardFar = new("dungeon.guard-far",
            "Aproxima-te do guarda.", "Come closer to the guard.");

        public static readonly Text Fighting = new("dungeon.fighting",
            "Não podes sair em combate. Espera {0} segundos sem combater.", "You cannot leave while fighting. Wait {0} seconds without fighting.");

        public static readonly Text TooManyOpen = new("dungeon.too-many-open",
            "Já tens cópias abertas a mais. Fecha ou espera que acabem.", "You have too many copies open. Close them or wait for them to end.");

        public static readonly Text RestClock = new("dungeon.rest-clock",
            "Falem com quem guarda o andar para seguir. Daqui a {0} min seguem sozinhos.",
            "Talk to the keeper of this floor to go on. In {0} min you go on by yourselves.");

        public static readonly Text RestLevelClock = new("dungeon.rest-level-clock",
            "Só alguém de nível {1} ou mais pode mandar seguir. Daqui a {0} min seguem, se houver alguém desse nível; senão a dungeon fecha.",
            "Only somebody of level {1} or higher may say when to go on. In {0} min you go on if somebody of that level is here, else the dungeon closes.");

        public static readonly Text RestNoClock = new("dungeon.rest-no-clock",
            "Falem com quem guarda o andar para seguir.", "Talk to the keeper of this floor to go on.");

        public static readonly Text RestLevelNoClock = new("dungeon.rest-level-no-clock",
            "Só alguém de nível {0} ou mais pode mandar seguir.", "Only somebody of level {0} or higher may say when to go on.");

        public static readonly Text RestNeedsLevel = new("dungeon.rest-needs-level",
            "Só alguém de nível {0} ou mais pode mandar seguir.", "Only somebody of level {0} or higher may say when to go on.");

        public static readonly Text RestWithoutIt = new("dungeon.rest-without-it",
            "Não tens o que é preciso para seguir: saíste da dungeon.", "You do not have what is asked to go on: you are out of the dungeon.");

        public static readonly Text RestNobodyHasIt = new("dungeon.rest-nobody-has-it",
            "Ninguém tem o que é preciso para seguir. A dungeon fecha.", "Nobody has what is asked to go on. The dungeon closes.");

        public static readonly Text PlaceLost = new("dungeon.place-lost",
            "O grupo seguiu enquanto estavas fora: perdeste o teu lugar na dungeon.", "The group went on while you were away: your place in the dungeon is gone.");

        public static readonly Text RestNobody = new("dungeon.rest-nobody",
            "Não há ninguém de nível {0} para seguir. A dungeon fecha.", "Nobody of level {0} is here to go on. The dungeon closes.");

        public static readonly Text RestBusy = new("dungeon.rest-busy",
            "Fecha primeiro a janela ou a pergunta que tens aberta.", "Close the window or the question you have open first.");

        public static readonly Text RestAsk = new("dungeon.rest-ask", "Seguimos para o próximo andar?", "Shall you go on to the next floor?");

        public static readonly Text RestGo = new("dungeon.rest-go", "Seguir", "Go on");

        public static readonly Text RestClockTakes = new("dungeon.rest-clock-takes",
            "No fim do tempo, o que é pedido para seguir é tirado a quem o tem; quem não o tem sai da dungeon.",
            "When the time ends, what is asked to go on is taken from who has it, and who has none leaves the dungeon.");

        public static readonly Text RestAskLacking = new("dungeon.rest-ask-lacking",
            "Membros presentes sem o que é pedido, que saem da dungeon se seguirem: {0}.",
            "Members present without what is asked, who leave the dungeon if you go on: {0}.");

        public static readonly Text RestStay = new("dungeon.rest-stay", "Ainda não", "Not yet");

        public static readonly Text SmithAsks = new("dungeon.smith-asks",
            "O ferreiro tem {0} % de hipóteses. Se falhar, a peça é destruída.", "The smith has a {0} % chance. If it fails, the piece is destroyed.");

        public static readonly Text SmithNoTry = new("dungeon.smith-no-try",
            "Já usaste a tua tentativa com o ferreiro nesta dungeon.", "You have used your try with the smith in this dungeon.");

        public static readonly Text SmithNotHisKind = new("dungeon.smith-not-his-kind",
            "Este ferreiro não trabalha este tipo de peça.", "This smith does not work this kind of piece.");

        public static readonly Text SmithGone = new("dungeon.smith-gone", "O ferreiro já se foi.", "The smith is gone.");

        public static readonly Text AskLine = new("dungeon.ask-line",
            "{0} abre a entrada: {1}. Entras com o grupo?", "{0} opens the entrance: {1}. Do you go in with the party?");

        public static readonly Text AskEnter = new("dungeon.ask-enter", "Entrar", "Enter");

        public static readonly Text AskRefuse = new("dungeon.ask-refuse", "Recusar", "Refuse");

        public static readonly Text Asking = new("dungeon.asking",
            "À espera da resposta do grupo ({0} segundos).", "Waiting for the answer of the party ({0} seconds).");

        public static readonly Text StillAsking = new("dungeon.still-asking",
            "O grupo ainda está a responder: faltam {0} segundos.", "The party is still answering: {0} seconds left.");

        public static readonly Text Refused = new("dungeon.refused",
            "{0} recusou. A entrada foi cancelada.", "{0} refused. The entry is cancelled.");

        public static readonly Text NoAnswer = new("dungeon.no-answer",
            "{0} não respondeu. A entrada foi cancelada.", "{0} did not answer. The entry is cancelled.");

        public static readonly Text Fought = new("dungeon.fought",
            "{0} entrou em combate. A entrada foi cancelada.", "{0} got into a fight. The entry is cancelled.");

        public static readonly Text Died = new("dungeon.died",
            "{0} morreu. A entrada foi cancelada.", "{0} died. The entry is cancelled.");

        public static readonly Text Left = new("dungeon.left",
            "{0} saiu do jogo, do mapa ou foi levado para outro sítio. A entrada foi cancelada.",
            "{0} left the game or the map, or was taken elsewhere. The entry is cancelled.");

        public static readonly Text PartyChanged = new("dungeon.party-changed",
            "O grupo mudou. A entrada foi cancelada.", "The party changed. The entry is cancelled.");

        public static readonly Text AskAgainWait = new("dungeon.ask-again-wait",
            "Alguém recusou. Espera {0} segundos antes de pedir outra vez.", "Somebody refused. Wait {0} seconds before asking again.");

        public static readonly Text Lacks = new("dungeon.lacks",
            "{0} precisa de {1} x {2} para entrar.", "{0} needs {1} x {2} to go in.");

        public static readonly Text NeedsQuest = new("dungeon.needs-quest",
            "{0} ainda não terminou a missão necessária para entrar.", "{0} has not finished the quest needed to go in.");

        public static readonly Text NeedsQuestNamed = new("dungeon.needs-quest-named",
            "{0} ainda não terminou a missão «{1}», necessária para entrar.", "{0} has not finished the quest \"{1}\", needed to go in.");

        public static readonly Text NeedsQuestNotTaken = new("dungeon.needs-quest-not-taken",
            "{0} ainda não aceitou a missão «{1}», necessária para entrar: tem de a aceitar primeiro, pela carta dela ou com quem a dá.",
            "{0} has not taken the quest \"{1}\", needed to go in: accept it first, from its letter or from who gives it.");

        public static readonly Text NotYet = new("dungeon.not-yet",
            "{0} só pode voltar a entrar daqui a {1} h e {2} min.", "{0} can only go in again in {1} h {2} min.");

        public static readonly Text PrizeWaiting = new("dungeon.prize-waiting",
            "{0} tem um prémio por receber. Faz espaço no inventário e fala com o guarda.", "{0} has a prize waiting. Make room in the bag and talk to the guard.");

        public static readonly Text PrizeReminder = new("dungeon.prize-reminder",
            "Tens um prémio de outra dungeon por receber: faz espaço no inventário e fala com o guarda dela.", "You have a prize from another dungeon waiting: make room in the bag and talk to its guard.");

        public static readonly Text PrizeNoRoom = new("dungeon.prize-no-room",
            "O prémio da dungeon espera por ti: faz espaço no inventário e fala com o guarda.", "Your dungeon prize waits: make room in the bag and talk to the guard.");

        public static readonly Text PrizeGiven = new("dungeon.prize-given",
            "Recebeste o prémio da dungeon: {0}.", "You received the dungeon prize: {0}.");

        public static readonly Text PrizeCapped = new("dungeon.prize-capped",
            "Já recebeste o prémio de hoje: só ganhas {0} de experiência.", "You already got today's prize: you only get {0} experience.");

        public static readonly Text PrizeCappedNone = new("dungeon.prize-capped-none",
            "Já recebeste o prémio de hoje: esta vitória não dá experiência.", "You already got today's prize: this win gives no experience.");

        public static readonly Text IdleCloses = new("dungeon.idle-closes",
            "Ninguém ataca nem ajuda há muito tempo: a cópia fecha em {0} segundos se ninguém combater.",
            "Nobody has fought or helped for a long time: the copy closes in {0} seconds unless somebody does.");

        public static readonly Text IdleClosed = new("dungeon.idle-closed",
            "A cópia fechou: ninguém combateu durante muito tempo.", "The copy closed: nobody fought for a long time.");

        public static readonly Text Broken = new("dungeon.broken",
            "A dungeon não pôde ser montada e fecha. Nada foi perdido.", "The dungeon could not be built and closes. Nothing was lost.");

        public static readonly Text PrizeOutOfDeaths = new("dungeon.prize-out-of-deaths",
            "Sem mortes restantes: sem prémio nem experiência da vitória.", "No deaths left: no prize and no experience from the win.");

        public static readonly Text NotInACopy = new("dungeon.not-in-a-copy",
            "Não estás numa cópia.", "You are not in a copy.");
    }
}
