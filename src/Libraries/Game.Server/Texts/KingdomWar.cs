using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>A player reads a kingdom by its colour, never by the name the code has for it</summary>
    public static Text KingdomColour(API.Game.Types.EEmpire kingdom) => kingdom switch
    {
        API.Game.Types.EEmpire.SHINSOO => Red,
        API.Game.Types.EEmpire.CHUNJO => Yellow,
        _ => Blue,
    };

    private static readonly Text Red = new("kingdom.red", "Vermelho", "Red");
    private static readonly Text Yellow = new("kingdom.yellow", "Amarelo", "Yellow");
    private static readonly Text Blue = new("kingdom.blue", "Azul", "Blue");

    /// <summary>The kingdom war (docs/design/combat/kingdom-war.md)</summary>
    public static class KingdomWar
    {
        public static readonly Text Off = new("kingdom-war.off", "Este servidor não tem guerra dos reinos.", "This server has no kingdom war.");
        public static readonly Text Soon = new("kingdom-war.soon",
            "A guerra dos reinos começa dentro de {0} minutos.",
            "The kingdom war begins in {0} minutes.");
        public static readonly Text Opened = new("kingdom-war.opened",
            "A guerra dos reinos abriu. Fala com o Administrador de Batalha para te inscreveres.",
            "The kingdom war is open. Talk to the Battle Administrator to sign up.");
        public static readonly Text SignUpClosed = new("kingdom-war.sign-up-closed",
            "As inscrições na guerra dos reinos fecharam.",
            "Sign-up for the kingdom war is closed.");
        public static readonly Text ClosedAlready = new("kingdom-war.closed-already", "As inscrições já estão fechadas.", "Sign-up is closed already.");
        public static readonly Text Over = new("kingdom-war.over", "A guerra dos reinos terminou.", "The kingdom war is over.");
        public static readonly Text Status = new("kingdom-war.status",
            "Guerra: inscrições {0}; Vermelho {1} ({2} no terreno); Amarelo {3} ({4}); Azul {5} ({6}).",
            "War: sign-up {0}; Red {1} ({2} on the ground); Yellow {3} ({4}); Blue {5} ({6}).");
        public static readonly Text IsOpen = new("kingdom-war.is-open", "abertas", "open");
        public static readonly Text IsClosed = new("kingdom-war.is-closed", "fechadas", "closed");
        public static readonly Text NotOpen = new("kingdom-war.not-open", "Não há nenhuma guerra dos reinos aberta.", "No kingdom war is open.");
        public static readonly Text AlreadyOpen = new("kingdom-war.already-open", "Já há uma guerra dos reinos aberta.", "A kingdom war is open already.");
        public static readonly Text NoGround = new("kingdom-war.no-ground",
            "Não foi possível abrir os terrenos da guerra.",
            "The war grounds could not be opened.");
        public static readonly Text Usage = new("kingdom-war.usage",
            "Usa /kingdomwar announce <minutos>, open, status, close ou stop.",
            "Use /kingdomwar announce <minutes>, open, status, close or stop.");
        public static readonly Text Hello = new("kingdom-war.hello",
            "Queres ir para a guerra?",
            "Do you want to go to war?");
        public static readonly Text Go = new("kingdom-war.go", "Ir para a guerra", "Go to war");
        public static readonly Text Leave = new("kingdom-war.leave", "Agora não", "Not now");
        public static readonly Text NotNow = new("kingdom-war.not-now", "Não podes ir agora.", "You cannot go now.");
        public static readonly Text NotForStaff = new("kingdom-war.not-for-staff",
            "A equipa não se inscreve na guerra.",
            "Staff do not sign up for the war.");
        public static readonly Text Level = new("kingdom-war.level",
            "A guerra é para os níveis {0} a {1}.",
            "The war is for levels {0} to {1}.");
        public static readonly Text OneCharacter = new("kingdom-war.one-character",
            "A tua conta já está inscrita com outra personagem.",
            "Your account has signed up with another character.");
        public static readonly Text Full = new("kingdom-war.full",
            "O teu reino já tem todos os lugares ocupados.",
            "Your kingdom has no place left.");
        public static readonly Text StillClosing = new("kingdom-war.still-closing",
            "A guerra anterior ainda está a fechar. Espera um momento.",
            "The last war is still closing. Wait a moment.");
        public static readonly Text Gate = new("kingdom-war.gate",
            "O portão do Reino {0} abriu. Ainda fechados: {1}.",
            "The gate of the {0} Kingdom is open. Still shut: {1}.");
        public static readonly Text LastGate = new("kingdom-war.last-gate",
            "O portão do Reino {0} abriu. Todos os portões estão abertos.",
            "The gate of the {0} Kingdom is open. No gate is shut.");
        public static readonly Text Late = new("kingdom-war.late",
            "O Reino {0} não abriu o portão a tempo e está fora da guerra.",
            "The {0} Kingdom did not open its gate in time and is out of the war.");
        public static readonly Text GateOpened = new("kingdom-war.gate-opened",
            "O portão do teu reino já abriu: já não entra mais ninguém.",
            "Your kingdom's gate is open: nobody else is admitted.");
        public static readonly Text KingdomOut = new("kingdom-war.kingdom-out",
            "O teu reino está fora desta guerra.",
            "Your kingdom is out of this war.");
        public static readonly Text StillOpening = new("kingdom-war.still-opening",
            "O terreno do teu reino ainda está a abrir. Espera um momento.",
            "Your kingdom's ground is still opening. Wait a moment.");
        public static readonly Text KeyWarning = new("kingdom-war.key-warning",
            "Leva a chave ao selo: daqui a {0} segundos volta ao sítio do boss.",
            "Take the key to the seal: in {0} seconds it goes back to the boss's place.");
        public static readonly Text KeyBack = new("kingdom-war.key-back",
            "A chave voltou ao sítio do boss.",
            "The key has gone back to the boss's place.");
        public static readonly Text KeyNotYet = new("kingdom-war.key-not-yet",
            "Ainda não podes voltar a apanhar a chave.",
            "You cannot take the key again yet.");
        public static readonly Text Fallen = new("kingdom-war.fallen",
            "Caíste. Ainda te podes levantar {0} vez(es) nesta guerra.",
            "You have fallen. You may stand up {0} more time(s) in this war.");
        public static readonly Text OutByFalls = new("kingdom-war.out-by-falls",
            "Caíste {0} vezes: estás fora desta guerra.",
            "You have fallen {0} times: you are out of this war.");
        public static readonly Text RoundOne = new("kingdom-war.round-one",
            "Primeira ronda: os três reinos combatem. Acaba aos {0} pontos ou em {1} minutos, e sai o reino com menos pontos.",
            "Round one: the three kingdoms fight. It ends at {0} points or in {1} minutes, and the kingdom with the fewest goes out.");
        public static readonly Text RoundTwo = new("kingdom-war.round-two",
            "Segunda ronda: ficam dois reinos, a começar de 0 pontos, e aparecem monstros. Ganha o primeiro a chegar aos {0} pontos, ou quem tiver mais ao fim de {1} minutos.",
            "Round two: two kingdoms are left, starting from 0 points, and monsters appear. The first to {0} points wins, or whoever has more after {1} minutes.");
        public static readonly Text Winner = new("kingdom-war.winner",
            "O Reino {0} ganhou a guerra! Tem {1} minutos para derrubar o boss.",
            "The {0} Kingdom won the war! It has {1} minutes to kill the boss.");
        public static readonly Text NoWinner = new("kingdom-war.no-winner",
            "Nenhum reino marcou pontos: a guerra acaba sem vencedor.",
            "No kingdom scored: the war ends with no winner.");
        public static readonly Text BossFell = new("kingdom-war.boss-fell",
            "O Reino {0} derrubou o boss e tem o bónus da guerra.",
            "The {0} Kingdom killed the boss and has the war's bonus.");
        public static readonly Text BossStands = new("kingdom-war.boss-stands",
            "O boss ficou de pé: a guerra acaba sem bónus.",
            "The boss is still standing: the war ends with no bonus.");
        public static readonly Text BossNobody = new("kingdom-war.boss-nobody",
            "O boss caiu sem um golpe do reino vencedor: a guerra acaba sem bónus.",
            "The boss fell with no blow of the winning kingdom: the war ends with no bonus.");
        public static readonly Text Bonus = new("kingdom-war.bonus",
            "Bónus de guerra do teu reino: +{0}% de experiência e +{1}% de drop durante mais {2} minutos.",
            "Your kingdom's war bonus: +{0}% experience and +{1}% drop for {2} more minutes.");
        public static readonly Text Score = new("kingdom-war.score", "Pontos: {0}", "Score: {0}");
        public static readonly Text RoundLost = new("kingdom-war.round-lost",
            "O Reino {0} teve menos pontos e está fora da guerra.",
            "The {0} Kingdom had the fewest points and is out of the war.");
        public static readonly Text Emptied = new("kingdom-war.emptied",
            "O Reino {0} já não tem ninguém em combate e está fora da guerra.",
            "The {0} Kingdom has nobody left in the fight and is out of the war.");
        public static readonly Text CalledOff = new("kingdom-war.called-off",
            "Só há um reino para combater: a guerra é anulada.",
            "Only one kingdom is left to fight: the war is called off.");
        public static readonly Text NotHere = new("kingdom-war.not-here",
            "Não podes fazer isso no terreno da guerra.",
            "You cannot do that on the war grounds.");
    }
}
