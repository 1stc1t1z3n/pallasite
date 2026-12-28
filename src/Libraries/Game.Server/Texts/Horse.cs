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

        public static readonly Text NameMenu = new("horse.name.menu", "Dar um nome ao cavalo", "Name my horse");

        public static readonly Text NameRide = new("horse.name.ride", "Montar", "Ride");

        public static readonly Text NameNow = new("horse.name.now", "O nome atual é {0}. Escreve o novo nome (2 a 12 letras ou números).", "The name now is {0}. Type the new name (2 to 12 letters or digits).");

        public static readonly Text NameNone = new("horse.name.none", "O cavalo ainda não tem nome. Escreve o nome (2 a 12 letras ou números).", "The horse has no name yet. Type the name (2 to 12 letters or digits).");

        public static readonly Text NameNoItem = new("horse.name.no-item", "Falta-te o Açúcar de Cavalo.", "You lack the Horse Sugar.");

        public static readonly Text NameTooShort = new("horse.name.too-short", "O nome é curto demais.", "The name is too short.");

        public static readonly Text NameTooLong = new("horse.name.too-long", "O nome é longo demais.", "The name is too long.");

        public static readonly Text NameBad = new("horse.name.bad", "Este nome não pode ser usado.", "This name cannot be used.");

        public static readonly Text NameNotSaved = new("horse.name.not-saved", "O nome não ficou guardado. Tenta outra vez.", "The name was not saved. Try again.");

        public static readonly Text ManualNoPath = new("horse.manual.no-path", "Escolhe primeiro um caminho de habilidades.", "Choose a skill path first.");

        public static readonly Text ManualNeedLevel = new("horse.manual.need-level", "Precisas de nível {0} para ler o Manual de Montada.", "You need level {0} to read the Horse Riding Manual.");

        public static readonly Text ManualTooManyPoints = new("horse.manual.too-many-points", "Gasta primeiro os teus pontos de montada.", "Spend your riding points first.");

        public static readonly Text ManualAllDone = new("horse.manual.all-done", "As tuas habilidades de montada já estão no máximo.", "Your riding skills are already at the top.");

        public static readonly Text ManualWait = new("horse.manual.wait", "Ainda tens de esperar {0} min para ler outro manual.", "You must wait {0} min before reading another manual.");

        public static readonly Text ManualWon = new("horse.manual.won", "Ganhaste 1 ponto de montada.", "You gained 1 riding point.");

        public static readonly Text ManualFailed = new("horse.manual.failed", "Não foi desta. O manual desfez-se.", "Not this time. The manual crumbled.");

        public static readonly Text RidingNeedsHorse = new("horse.riding.needs-horse", "Esta habilidade só funciona num cavalo militar.", "This skill only works on a military horse.");

        public static readonly Text RidingNotSet = new("horse.riding.not-set", "Esta habilidade ainda não tem valores definidos neste servidor.", "This skill has no values set on this server yet.");

        public static readonly Text NameDone = new("horse.name.done", "O nome do cavalo foi mudado.", "The name of the horse has been changed.");

        public static readonly Text NameEnding = new("horse.name.ending", "O nome do teu cavalo acaba daqui a menos de 1 dia.", "The name of your horse ends in less than 1 day.");

        public static readonly Text NameEnded = new("horse.name.ended", "O nome do teu cavalo acabou.", "The name of your horse has ended.");

        public static readonly Text HiredHorse = new("horse.hired", "É um cavalo alugado.", "It is a hired horse.");

        public static readonly Text Fed = new("horse.fed", "O teu cavalo comeu.", "Your horse ate.");

        public static readonly Text WrongFood = new("horse.wrong-food", "Esta comida não serve ao teu cavalo.", "This food does not suit your horse.");

        public static readonly Text NotHungry = new("horse.not-hungry", "O teu cavalo não tem fome.", "Your horse is not hungry.");

        public static readonly Text NoFood = new("horse.no-food", "Não tens comida para o teu cavalo.", "You have no food for your horse.");

        public static readonly Text NotDead = new("horse.not-dead", "O teu cavalo está vivo.", "Your horse is alive.");

        public static readonly Text NoHerb = new("horse.no-herb", "Falta-te a erva certa para o teu cavalo.", "You lack the right herb for your horse.");

        public static readonly Text Revived = new("horse.revived", "O teu cavalo voltou à vida.", "Your horse is back to life.");

        public static readonly Text MedalAtStable = new("horse.medal-at-stable", "Leva a medalha ao Rapaz do Estábulo.", "Take the medal to the Stable Boy.");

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
