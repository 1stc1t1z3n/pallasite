using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The answers of the GM commands</summary>
    public static class Gm
    {
        public static readonly Text TargetNotFound = new("gm.target-not-found",
            "Alvo não encontrado.",
            "Target not found.");

        public static readonly Text NameChangeAsked = new("gm.name-change-asked",
            "{0} vai ter de escolher um novo nome.",
            "{0} will have to choose a new name.");

        public static readonly Text NoTarget = new("gm.no-target",
            "Não indicaste nenhum alvo.",
            "No target given.");

        public static readonly Text Advanced = new("gm.advanced",
            "Subiste para o nível {0}.",
            "You have advanced to level {0}.");

        public static readonly Text NotAdvanced = new("gm.not-advanced",
            "{0} fica no nível {1}: passaria do nível máximo.",
            "{0} stays at level {1}: that would pass the last level.");

        public static readonly Text UnknownApply = new("gm.unknown-apply",
            "Tipo de bónus desconhecido: {0}",
            "Unknown apply type: {0}");

        public static readonly Text AffectAdded = new("gm.affect-added",
            "{0} dado a {2} durante {1} s.",
            "Gave {2} {0} for {1} s.");

        public static readonly Text TeleportingHere = new("gm.teleporting-here",
            "A trazer {0} para a tua posição.",
            "Teleporting {0} to your position.");

        public static readonly Text DestinationNotFound = new("gm.destination-not-found",
            "Destino não encontrado.",
            "Destination not found.");

        public static readonly Text TeleportingTo = new("gm.teleporting-to",
            "A teleportar para {0}.",
            "Teleporting to {0}.");

        public static readonly Text NoRoom = new("gm.no-room",
            "Não há espaço no inventário.",
            "There is no room in the inventory.");

        public static readonly Text ItemNotFound = new("gm.item-not-found",
            "Item não encontrado.",
            "Item not found.");

        public static readonly Text SkillBookNotFound = new("gm.skill-book-not-found",
            "Livro de habilidade ({0:D}) não encontrado.",
            "Skill book ({0:D}) not found.");

        public static readonly Text MapAmbiguous = new("gm.map-ambiguous",
            "O nome do mapa é ambíguo:",
            "The map name is ambiguous:");

        public static readonly Text UnknownMap = new("gm.unknown-map",
            "Mapa desconhecido.",
            "Unknown map.");

        public static readonly Text PositionNotPositive = new("gm.position-not-positive",
            "As posições X e Y têm de ser positivas.",
            "The X and Y positions must be positive.");

        public static readonly Text NoMonsterGroup = new("gm.no-monster-group",
            "Não há nenhum grupo de monstros com esse id.",
            "There is no monster group with that id.");

        public static readonly Text NoMonster = new("gm.no-monster",
            "Não há nenhum monstro com esse id.",
            "There is no monster with that id.");

        public static readonly Text MapNotFound = new("gm.map-not-found",
            "O mapa não foi encontrado (não devia acontecer).",
            "The map was not found (this should not happen).");

        public static readonly Text MonsterSpawned = new("gm.monster-spawned",
            "Monstro criado em ({0}|{1}).",
            "Monster spawned at ({0}|{1}).");

        public static readonly Text GuildId = new("gm.guild-id",
            "Id da Guild: {0:D}",
            "Guild id: {0:D}");

        public static readonly Text GuildOwnerId = new("gm.guild-owner-id",
            "Id do dono da Guild: {0:D}",
            "Guild owner id: {0:D}");

        public static readonly Text NoticeUsage = new("gm.notice-usage",
            "Uso: /notice <mensagem>",
            "Usage: /notice <message>");

        public static readonly Text PermissionsReloaded = new("gm.permissions-reloaded",
            "Permissões recarregadas.",
            "Permissions reloaded.");

        public static readonly Text SanctionUsage = new("gm.sanction-usage",
            "Uso: a conta, os minutos (0: até ser levantada) e o motivo entre aspas.",
            "Usage: the account, the minutes (0: until lifted) and the reason in quotes.");

        public static readonly Text MinutesNegative = new("gm.minutes-negative",
            "Os minutos não podem ser negativos.",
            "The minutes cannot be negative.");

        public static readonly Text AccountNotFound = new("gm.account-not-found",
            "Conta não encontrada.",
            "Account not found.");

        public static readonly Text Suspended = new("gm.suspended",
            "Conta {0} suspensa.",
            "Account {0} suspended.");

        public static readonly Text Banned = new("gm.banned",
            "Conta {0} banida.",
            "Account {0} banned.");

        public static readonly Text Muted = new("gm.muted",
            "Chat da conta {0} bloqueado.",
            "Account {0} muted.");

        public static readonly Text LiftUsage = new("gm.lift-usage",
            "Uso: /lift <conta> [\"motivo\"]",
            "Usage: /lift <account> [\"reason\"]");

        public static readonly Text Lifted = new("gm.lifted",
            "{0} sanções levantadas da conta {1}.",
            "{0} sanctions lifted from {1}.");

        public static readonly Text SanctionNoAccount = new("gm.sanction-no-account",
            "Não tens conta: não podes dar sanções.",
            "You have no account: you cannot give sanctions.");

        public static readonly Text SanctionOwnAccount = new("gm.sanction-own-account",
            "Não podes sancionar a tua própria conta.",
            "You cannot sanction your own account.");

        public static readonly Text SanctionSameRank = new("gm.sanction-same-rank",
            "Essa conta tem as mesmas permissões que tu, ou mais.",
            "That account has the same permissions as you, or more.");

        public static readonly Text SetTypeInvalid = new("gm.set-type-invalid",
            "Tipo inválido. Opções: {0}",
            "Type not valid. Options: {0}");

        public static readonly Text YangTooMuch = new("gm.yang-too-much",
            "O jogador ficaria com 2.000.000.000 de yang ou mais: não alterado.",
            "The player would have 2,000,000,000 yang or more: not changed.");

        public static readonly Text FlagName = new("gm.flag-name",
            "Usa: /eventflag <nome> [valor]. Nome: minúsculas, números, _ e -, até 64.",
            "Use: /eventflag <name> [value]. Name: lower case, digits, _ and -, up to 64.");

        public static readonly Text FlagRange = new("gm.flag-range",
            "O valor fica entre -10^15 e 10^15.",
            "The value stays between -10^15 and 10^15.");

        public static readonly Text FlagValue = new("gm.flag-value",
            "{0} = {1:D}",
            "{0} = {1:D}");

        public static readonly Text QuestUnknown = new("gm.quest-unknown",
            "{0} não tem uma missão com esse id.",
            "{0} has no quest with that id.");

        public static readonly Text QuestNone = new("gm.quest-none",
            "{0} não tem missões com estado.",
            "{0} has no quest with a state.");

        public static readonly Text QuestValue = new("gm.quest-value",
            "Flag, estado ou valor inválido.",
            "Flag, state or value not valid.");

        public static readonly Text QuestFull = new("gm.quest-full",
            "A missão não aceita mais flags.",
            "The quest takes no more flags.");

        public static readonly Text QuestNoFlag = new("gm.quest-no-flag",
            "A missão não tem essa flag.",
            "The quest does not have that flag.");

        public static readonly Text ValueInvalid = new("gm.value-invalid",
            "Valor inválido.",
            "Value not valid.");

        public static readonly Text StatusSeconds = new("gm.status-seconds",
            "A duração vai de 1 a {0:D} segundos.",
            "The duration goes from 1 to {0:D} seconds.");

        public static readonly Text StatusApplied = new("gm.status-applied",
            "Efeito posto em {0} por {1:D} segundo(s).",
            "Effect put on {0} for {1:D} second(s).");

        public static readonly Text StatusNotApplied = new("gm.status-not-applied",
            "O efeito não pegou em {0}.",
            "The effect did not take on {0}.");

        public static readonly Text NoAffects = new("gm.no-affects",
            "{0} não tem efeitos.",
            "{0} has no affects.");

        public static readonly Text AffectsRemoved = new("gm.affects-removed",
            "Efeitos tirados a {0}.",
            "Affects taken off {0}.");

        public static readonly Text JobInvalid = new("gm.job-invalid",
            "Classe inválida.",
            "Job not valid.");

        public static readonly Text ItemBusy = new("gm.item-busy",
            "Fecha a troca ou a loja primeiro.",
            "Close the trade or the shop first.");

        public static readonly Text ItemCellEmpty = new("gm.item-cell-empty",
            "Não há item na posição {0:D} da mochila.",
            "There is no item in cell {0:D} of the bag.");

        public static readonly Text ItemNotChangeable = new("gm.item-not-changeable",
            "Este item não pode receber essa alteração.",
            "This item cannot take that change.");

        public static readonly Text ItemChanged = new("gm.item-changed",
            "Item alterado.",
            "Item changed.");

        public static readonly Text MonsterUnknown = new("gm.monster-unknown",
            "Não há monstro com esse número.",
            "There is no monster with that number.");
        public static readonly Text NoticeMapUsage = new("gm.notice-map-usage",
            "Usa: /notice_map \"mensagem\"",
            "Use: /notice_map \"message\"");

        public static readonly Text NoSkillWaits = new("gm.no-skill-waits",
            "As tuas skills já não esperam, até saíres.",
            "Your skills no longer wait, until you log out.");
        public static readonly Text AllDuelsEnded = new("gm.all-duels-ended",
            "Duelos terminados: {0:D}. A fila continua.",
            "Duels ended: {0:D}. The queue goes on.");

        public static readonly Text QuestPageOpen = new("gm.quest-page-open",
            "{0} está a ler essa missão. Tenta quando fechar a janela.",
            "{0} is reading that quest. Try again when the window is closed.");

        public static readonly Text NoDuels = new("gm.no-duels",
            "Não há duelos de arena.",
            "There are no arena duels.");

        public static readonly Text NotInDuel = new("gm.not-in-duel",
            "{0} não está num duelo de arena.",
            "{0} is not in an arena duel.");

        public static readonly Text DuelsEnded = new("gm.duels-ended",
            "Duelos terminados: {0:D}.",
            "Duels ended: {0:D}.");

        public static readonly Text NoWars = new("gm.no-wars",
            "Não há guerras de Guild.",
            "There are no Guild wars.");

        public static readonly Text NoSuchWar = new("gm.no-such-war",
            "Não há uma guerra entre {0} e {1} que possa acabar agora.",
            "There is no war between {0} and {1} that can be ended now.");

        public static readonly Text WarEnding = new("gm.war-ending",
            "A terminar a guerra entre {0} e {1}.",
            "Ending the war between {0} and {1}.");

        public static readonly Text WeaponDamage = new("gm.weapon-damage",
            "Dano da arma: {0}-{1}",
            "Weapon damage: {0}-{1}");

        public static readonly Text AttackDamage = new("gm.attack-damage",
            "Dano de ataque: {0}-{1}",
            "Attack damage: {0}-{1}");

        public static readonly Text DamageTraceOn = new("gm.damage-trace-on",
            "Registo de dano ligado.",
            "Damage trace on.");

        public static readonly Text DamageTraceOff = new("gm.damage-trace-off",
            "Registo de dano desligado.",
            "Damage trace off.");

        public static readonly Text WhoPlayers = new("gm.who-players",
            "Jogadores: {0} ({1} neste servidor)",
            "Players: {0} ({1} on this server)");

        public static readonly Text WhoEmpires = new("gm.who-empires",
            "Reinos: {0} / {1} / {2}",
            "Empires: {0} / {1} / {2}");

        public static readonly Text WatchingOn = new("gm.watching-on",
            "Estás invisível a observar. Volta a escrever /invisible para aparecer.",
            "You are invisible and watching. Type /invisible again to appear.");

        public static readonly Text WatchingOff = new("gm.watching-off",
            "Deixaste de estar invisível.",
            "You are no longer invisible.");

        public static readonly Text Watching = new("gm.watching",
            "Estás a observar: não podes fazer isso.",
            "You are watching: you cannot do that.");

        public static readonly Text WatchingNotNow = new("gm.watching-not-now",
            "Não podes ficar invisível agora.",
            "You cannot turn invisible now.");
    }
}
