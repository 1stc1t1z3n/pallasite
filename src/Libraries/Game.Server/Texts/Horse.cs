using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The horse (docs/design/horse.md)</summary>
    public static class Horse
    {
        public static readonly Text None = new("horse.none", "Ainda não tens um cavalo.", "You do not have a horse yet.");

        public static readonly Text CannotMount = new("horse.cannot-mount", "Não podes montar agora.", "You cannot mount now.");

        public static readonly Text Dead = new("horse.dead", "O teu cavalo morreu.", "Your horse is dead.");

        public static readonly Text Tired = new("horse.tired", "O teu cavalo está cansado.", "Your horse is tired.");

        public static readonly Text TooSoon = new("horse.too-soon", "Espera um momento.", "Wait a moment.");

        public static readonly Text Threw = new("horse.threw", "O cavalo está exausto e atirou-te ao chão.", "The horse is exhausted and threw you off.");

        public static readonly Text NotInTheSaddle = new("horse.not-in-the-saddle", "Não podes fazer isso a cavalo.", "You cannot do that on horseback.");

        public static readonly Text Died = new("horse.died", "O teu cavalo morreu de fome.", "Your horse died of hunger.");

        public static readonly Text NotHere = new("horse.not-here", "Não podes montar numa dungeon nem num combate de arena.", "You cannot ride in a dungeon or an arena match.");

        public static readonly Text AfterPvp = new("horse.after-pvp", "Não podes montar logo depois de um combate contra jogadores.", "You cannot mount right after fighting players.");

        public static readonly Text CallFirst = new("horse.call-first", "Chama primeiro o teu cavalo.", "Call your horse first.");

        public static readonly Text TooFar = new("horse.too-far", "O teu cavalo está longe.", "Your horse is too far away.");

        public static readonly Text HorseOf = new("horse.of", "Cavalo de {0}", "{0}'s horse");

        public static readonly Text Came = new("horse.came", "O teu cavalo vem ter contigo.", "Your horse comes to you.");

        public static readonly Text DidNotCome = new("horse.did-not-come", "O cavalo não veio. Tenta outra vez.", "The horse did not come. Try again.");

        public static readonly Text NoSp = new("horse.no-sp", "Precisas de {0} SP para chamar o cavalo.", "You need {0} SP to call the horse.");

        public static readonly Text CallWait = new("horse.call-wait", "Espera um pouco antes de chamares o cavalo outra vez.", "Wait a moment before you call your horse again.");

        public static readonly Text Here = new("horse.here", "O teu cavalo já está aqui.", "Your horse is already here.");

        public static readonly Text SentAway = new("horse.sent-away", "Mandaste o cavalo para casa.", "You sent the horse home.");

        public static readonly Text TicketLevel = new("horse.ticket.level", "Só podes alugar um cavalo a partir do nível {0}.", "You can hire a horse from level {0}.");

        public static readonly Text TicketOwn = new("horse.ticket.own", "Já tens um cavalo teu: não precisas de bilhete.", "You have a horse of your own: you need no ticket.");

        public static readonly Text TicketNoYang = new("horse.ticket.no-yang", "Um bilhete custa {0} Yang e não tens o suficiente.", "A ticket costs {0} Yang and you do not have enough.");

        public static readonly Text TicketBusy = new("horse.ticket.busy", "Fecha primeiro o que tens aberto.", "Close what you have open first.");

        public static readonly Text TicketBought = new("horse.ticket.bought", "Alugaste um cavalo por {0} minutos. Boa viagem!", "You have hired a horse for {0} minutes. Safe travels!");

        public static readonly Text TicketHeld = new("horse.ticket.held", "Já alugaste um cavalo: restam {0} minuto(s). Não pagas outra vez.", "You have hired a horse already: {0} minute(s) left. You do not pay again.");

        public static readonly Text TicketEnded = new("horse.ticket.ended", "O bilhete acabou e o cavalo voltou para a cavalariça.", "Your ticket has run out and the horse went back to the stable.");

        public static readonly Text StableTest = new("horse.stable.test", "O teste do cavalo", "The horse test");

        public static readonly Text StableTestOpen = new("horse.stable.test-open", "O meu teste", "My test");

        public static readonly Text StableSeal = new("horse.stable.seal", "A minha miniatura", "My picture");

        public static readonly Text TestNeedLevel = new("horse.test.need-level", "Só a partir do nível {0} podes fazer o teste.", "You can take the test from level {0}.");

        public static readonly Text TestNeedYang = new("horse.test.need-yang", "O cavalo custa {0} Yang. Volta quando os tiveres.", "The horse costs {0} Yang. Come back when you have it.");

        public static readonly Text NameMenu = new("horse.name.menu", "Dar um nome ao cavalo", "Name my horse");

        public static readonly Text NameRide = new("horse.name.ride", "Montar", "Ride");

        public static readonly Text NameNow = new("horse.name.now", "O nome atual é {0}. Escreve o novo nome (2 a 12 letras ou números).", "The name now is {0}. Type the new name (2 to 12 letters or digits).");

        public static readonly Text NameNone = new("horse.name.none", "O cavalo ainda não tem nome. Escreve o nome (2 a 12 letras ou números).", "The horse has no name yet. Type the name (2 to 12 letters or digits).");

        public static readonly Text NameNoItem = new("horse.name.no-item", "Falta-te o Açúcar de Cavalo.", "You lack the Horse Sugar.");

        public static readonly Text NameTooShort = new("horse.name.too-short", "O nome é curto demais.", "The name is too short.");

        public static readonly Text NameTooLong = new("horse.name.too-long", "O nome é longo demais.", "The name is too long.");

        public static readonly Text NameBad = new("horse.name.bad", "Este nome não pode ser usado.", "This name cannot be used.");

        public static readonly Text NameNotSaved = new("horse.name.not-saved", "O nome não ficou guardado. Tenta outra vez.", "The name was not saved. Try again.");

        public static readonly Text TrainName = new("horse.train.name", "Treino do cavalo", "Horse training");

        public static readonly Text TrainStart = new("horse.train.start", "Treinar o meu cavalo", "Train my horse");

        public static readonly Text TrainBigStart = new("horse.train.big-start", "Começar o grande teste", "Start the big test");

        public static readonly Text TrainProgress = new("horse.train.progress", "Como vai o teste?", "How is the test going?");

        public static readonly Text TrainGiveUp = new("horse.train.give-up", "Desistir do teste", "Give up the test");

        public static readonly Text TrainReport = new("horse.train.report", "Dar conta do teste", "Report the test");

        public static readonly Text TrainTake = new("horse.train.take", "Receber o cavalo", "Receive the horse");

        public static readonly Text TrainClose = new("horse.train.close", "Fechar", "Close");

        public static readonly Text TrainNoTest = new("horse.train.no-test", "Não há teste para o próximo nível do teu cavalo.", "There is no test for the next level of your horse.");
        public static readonly Text TrainNoRideHere = new("horse.train.no-ride-here", "Não há nenhum percurso para este nível neste mapa. Fala com o Rapaz do Estábulo de outro mapa.", "There is no ride for this level on this map. Talk to the Stable Boy of another map.");

        public static readonly Text TrainNeedMedal = new("horse.train.need-medal", "Precisas de uma Medalha de Cavalo.", "You need a Horse Medal.");

        public static readonly Text TrainNeedRide = new("horse.train.need-ride", "Tens de estar montado.", "You must be riding.");

        public static readonly Text TrainTired = new("horse.train.tired", "O teu cavalo tem de ter mais de 10 % de vida e de resistência.", "Your horse needs more than 10 % of health and stamina.");

        public static readonly Text TrainWait = new("horse.train.wait", "Ainda não podes fazer outro teste: faltam cerca de {0} horas.", "You cannot take another test yet: about {0} hours are left.");

        public static readonly Text TrainNeedLevel = new("horse.train.need-level", "Precisas de nível {0}.", "You need level {0}.");

        public static readonly Text TrainNeedItem = new("horse.train.need-item", "Falta-te o item {0}.", "You lack the item {0}.");

        public static readonly Text TrainNeedHorse = new("horse.train.need-horse", "O teu cavalo tem de estar vivo e ser do nível {0}.", "Your horse must be alive and of level {0}.");

        public static readonly Text TrainRideStarted = new("horse.train.ride-started", "O teste começou: cavalga até {0} sítios sem desmontar.", "The test has begun: ride to {0} places without getting off.");

        public static readonly Text TrainRideOrdered = new("horse.train.ride-ordered", "Pela ordem dada.", "In the given order.");

        public static readonly Text TrainHuntStarted = new("horse.train.hunt-started", "O teste começou: abate {0} monstros {1} sem desmontar.", "The test has begun: slay {0} {1} without getting off.");

        public static readonly Text TrainStep = new("horse.train.step", "Feito: {0} de {1}.", "Done: {0} of {1}.");

        public static readonly Text TrainBack = new("horse.train.back", "Voltaste ao fim do teste: fala com o Rapaz do Estábulo.", "The test is done: talk to the Stable Boy.");

        public static readonly Text TrainFailed = new("horse.train.failed", "O teste falhou. A medalha e a espera ficam como estavam.", "The test failed. The medal and the wait stay as they were.");

        public static readonly Text TrainWon = new("horse.train.won", "O teu cavalo subiu para o nível {0}.", "Your horse is now level {0}.");

        public static readonly Text ManualNoPath = new("horse.manual.no-path", "Escolhe primeiro um caminho de habilidades.", "Choose a skill path first.");

        public static readonly Text ManualNeedLevel = new("horse.manual.need-level", "Precisas de nível {0} para ler o Manual de Montada.", "You need level {0} to read the Horse Riding Manual.");

        public static readonly Text ManualTooManyPoints = new("horse.manual.too-many-points", "Gasta primeiro os teus pontos de montada.", "Spend your riding points first.");

        public static readonly Text ManualAllDone = new("horse.manual.all-done", "As tuas habilidades de montada já estão no máximo.", "Your riding skills are already at the top.");

        public static readonly Text ManualWait = new("horse.manual.wait", "Ainda tens de esperar {0} min para ler outro manual.", "You must wait {0} min before reading another manual.");

        public static readonly Text ManualWon = new("horse.manual.won", "Ganhaste 1 ponto de montada.", "You gained 1 riding point.");

        public static readonly Text ManualFailed = new("horse.manual.failed", "Não foi desta. O manual desfez-se.", "Not this time. The manual crumbled.");

        public static readonly Text RidingNeedsHorse = new("horse.riding.needs-horse", "Esta habilidade só funciona num cavalo militar.", "This skill only works on a military horse.");

        public static readonly Text RidingNotSet = new("horse.riding.not-set", "Esta habilidade ainda não tem valores definidos neste servidor.", "This skill has no values set on this server yet.");

        public static readonly Text TrainPlace = new("horse.train.place", "Ponto {0}", "Place {0}");

        public static readonly Text TrainMoved = new("horse.train.moved", "Foste levado para outro sítio: o teste terminou.", "You were taken somewhere else: the test is over.");

        public static readonly Text TrainLost = new("horse.train.lost", "Não foi desta. A espera foi apagada.", "Not this time. The wait is cleared.");

        public static readonly Text TrainNoRoom = new("horse.train.no-room", "Não tens espaço na mochila.", "You have no room in your bag.");

        public static readonly Text TrainBigStarted = new("horse.train.big-started", "O grande teste começou: {0} abates em {1} minutos. Contam os do teu grupo. A medalha ficou com o Rapaz.", "The big test has begun: {0} kills in {1} minutes. Your party's count. The Stable Boy kept the medal.");

        public static readonly Text TrainBigProgress = new("horse.train.big-progress", "{0} de {1}; faltam cerca de {2} minutos.", "{0} of {1}; about {2} minutes are left.");

        public static readonly Text TrainBigPassed = new("horse.train.big-passed", "Passaste! Fala com o Rapaz do Estábulo.", "You passed! Talk to the Stable Boy.");

        public static readonly Text TrainBigLate = new("horse.train.big-late", "O tempo acabou. A medalha perdeu-se.", "Time is up. The medal is lost.");

        public static readonly Text TrainBigGaveUp = new("horse.train.big-gave-up", "Desististe. A medalha perdeu-se.", "You gave up. The medal is lost.");

        public static readonly Text TrainBigReported = new("horse.train.big-reported", "Está bem. Volta daqui a cerca de {0} horas.", "Very well. Come back in about {0} hours.");

        public static readonly Text TrainBigWaiting = new("horse.train.big-waiting", "Ainda faltam cerca de {0} horas.", "About {0} hours are left.");

        public static readonly Text TrainBigPay = new("horse.train.big-pay", "Precisas de {0} Yang e do item {1}.", "You need {0} Yang and the item {1}.");

        public static readonly Text NameDone = new("horse.name.done", "O nome do cavalo foi mudado.", "The name of the horse has been changed.");

        public static readonly Text NameEnding = new("horse.name.ending", "O nome do teu cavalo acaba daqui a menos de 1 dia.", "The name of your horse ends in less than 1 day.");

        public static readonly Text NameEnded = new("horse.name.ended", "O nome do teu cavalo acabou.", "The name of your horse has ended.");

        public static readonly Text TestOwn = new("horse.test.own", "Já tens um cavalo.", "You have a horse already.");

        public static readonly Text TestStarted = new("horse.test.started", "O teste começou: {0} abates em {1} minutos. Só contam os teus.", "The test has begun: {0} kills in {1} minutes. Only your own count.");

        public static readonly Text TestProgress = new("horse.test.progress", "O teste: {0} de {1} abates.", "The test: {0} of {1} kills.");

        public static readonly Text TestFailed = new("horse.test.failed", "O tempo do teste acabou. Podes tentar outra vez.", "The time of the test is over. You can try again.");

        public static readonly Text TestPassed = new("horse.test.passed", "Fizeste o teste! Fala com o Rapaz do Estábulo.", "You passed the test! Speak to the Stable Boy.");

        public static readonly Text TestPaid = new("horse.test.paid", "Pagamento recebido. O Rapaz do Estábulo faz a Miniatura do Cavalo em {0} hora(s).", "Payment received. The Stable Boy makes the Horse Picture in {0} hour(s).");

        public static readonly Text SealWait = new("horse.seal.wait", "A Miniatura do Cavalo ainda não está pronta: faltam {0} hora(s).", "The Horse Picture is not ready: {0} hour(s) left.");

        public static readonly Text SealHasHorse = new("horse.seal.has-horse", "Já tens um cavalo, por isso não precisas da Miniatura do Cavalo. Devolvi-te os {0} yang.", "You already have a horse, so you do not need the Horse Picture. Your {0} yang are back.");

        public static readonly Text SealYangFull = new("horse.seal.yang-full", "Tens yang a mais para receber de volta os {0} yang. Gasta algum e volta cá.", "You hold too much yang to get your {0} yang back. Spend some and come back.");

        public static readonly Text SealNoRoom = new("horse.seal.no-room", "Faz espaço na mochila: a Miniatura do Cavalo espera por ti.", "Make room in your bag: the Horse Picture waits for you.");

        public static readonly Text SealGiven = new("horse.seal.given", "A Miniatura do teu Cavalo está pronta!", "The Horse Picture of your horse is ready!");

        public static readonly Text HiredHorse = new("horse.hired", "É um cavalo alugado.", "It is a hired horse.");

        public static readonly Text Fed = new("horse.fed", "O teu cavalo comeu.", "Your horse ate.");

        public static readonly Text WrongFood = new("horse.wrong-food", "Esta comida não serve ao teu cavalo.", "This food does not suit your horse.");

        public static readonly Text NotHungry = new("horse.not-hungry", "O teu cavalo não tem fome.", "Your horse is not hungry.");

        public static readonly Text NoFood = new("horse.no-food", "Não tens comida para o teu cavalo.", "You have no food for your horse.");

        public static readonly Text NotDead = new("horse.not-dead", "O teu cavalo está vivo.", "Your horse is alive.");

        public static readonly Text NoHerb = new("horse.no-herb", "Falta-te a erva certa para o teu cavalo.", "You lack the right herb for your horse.");

        public static readonly Text Revived = new("horse.revived", "O teu cavalo voltou à vida.", "Your horse is back to life.");

        public static readonly Text HerbAtStable = new("horse.herb-at-stable", "Entrega a erva ao Rapaz do Estábulo.", "Give the herb to the Stable Boy.");

        public static readonly Text StableRevive = new("horse.stable.revive", "Reviver o meu cavalo", "Revive my horse");

        public static readonly Text StableHello = new("horse.stable.hello", "Bem-vindo à cavalariça! Alugo cavalos por {0} minutos, a partir do nível {1}.", "Welcome to the stable! I hire out horses for {0} minutes, from level {1}.");

        public static readonly Text StableHire = new("horse.stable.hire", "Alugar um cavalo ({0} Yang)", "Hire a horse ({0} Yang)");

        public static readonly Text StableClose = new("horse.stable.close", "Fechar", "Close");

        public static readonly Text StableName = new("horse.stable.name", "Cavalariça", "Stable");

        public static readonly Text Given = new("horse.given", "Cavalo de nível {0}.", "Horse of level {0}.");

        public static readonly Text BadLevel = new("horse.bad-level", "O nível do cavalo vai de 0 a {0}.", "The level of the horse goes from 0 to {0}.");

        public static readonly Text Taken = new("horse.taken", "O cavalo foi retirado.", "The horse was taken away.");
    }
}
