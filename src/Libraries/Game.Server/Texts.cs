using Pallasite.API;

namespace Pallasite.Game;

/// <summary>
/// The texts the core sends to players, in European Portuguese and in English (<see cref="Text"/>). One field per text;
/// a plugin declares its own the same way. <c>TextsTests</c> checks every field of this class.
/// </summary>
public static class Texts
{
    public static readonly Text LanguageUsage = new("language.usage",
        "Uso: /language pt|en",
        "Usage: /language pt|en");

    public static readonly Text LanguageChanged = new("language.changed",
        "Idioma: português.",
        "Language: English.");

    public static readonly Text RefineOutcomeUnknown = new("refine.outcome-unknown",
        "Não foi possível confirmar a melhoria: ela pode ter sido gravada. Vais ser desligado; ao entrares vês o resultado.",
        "The upgrade could not be confirmed: it may have been saved. You will be disconnected; log in again to see the result.");

    public static readonly Text TradesRefusedOn = new("trade.refuse-on",
        "Recusas trocas: ninguém te pode abrir uma janela de troca.",
        "You refuse trades: nobody can open a trade window with you.");

    public static readonly Text TradesRefusedOff = new("trade.refuse-off",
        "Voltas a aceitar trocas.",
        "You accept trades again.");

    public static readonly Text TradeRefusedBy = new("trade.refused-by",
        "{0} não aceita trocas.",
        "{0} does not accept trades.");

    public static readonly Text TradeNoSpace = new("trade.no-space",
        "A troca continua aberta: {0} não tem espaço no inventário. Tirem itens ou libertem espaço e aceitem de novo.",
        "The trade stays open: {0} has no room in the bag. Take items out or make room, and accept again.");

    public static readonly Text BagFull = new("bag.full",
        "Não tens espaço no inventário.",
        "You have no room in your bag.");

    public static readonly Text PickedUp = new("bag.picked-up",
        "Apanhaste {0}x {1}.",
        "You picked up {0}x {1}.");

    public static readonly Text PickedUpPartly = new("bag.picked-up-partly",
        "Apanhaste {0}x {1}; o resto ficou no chão porque não cabe no inventário.",
        "You picked up {0}x {1}; the rest stays on the ground because it does not fit in your bag.");

    public static readonly Text LanguageNotSaved = new("language.not-saved",
        "Não foi possível guardar o idioma: só fica até saíres. Tenta outra vez mais tarde.",
        "The language could not be saved: it lasts until you log out. Try again later.");

    // What a player reads when the client asks for a feature the server does not have yet (S2-18): the packet is read,
    // nothing else happens. A feature that arrives takes its packets out of NotAvailableYetHandlers.
    public static readonly Text FriendsSelf = new("friends.self",
        "Não podes adicionar-te a ti próprio.",
        "You cannot add yourself.");

    public static readonly Text FriendsAlready = new("friends.already",
        "{0} já é teu amigo.",
        "{0} is already your friend.");

    public static readonly Text FriendsFull = new("friends.full",
        "A tua lista de amigos está cheia ({0}).",
        "Your friends list is full ({0}).");

    public static readonly Text FriendsUnknown = new("friends.unknown",
        "Não existe nenhum personagem com o nome {0}.",
        "There is no character called {0}.");

    public static readonly Text FriendsRequestSent = new("friends.request-sent",
        "Pedido de amizade enviado a {0}.",
        "Friend request sent to {0}.");

    public static readonly Text FriendsRequestPending = new("friends.request-pending",
        "Já pediste a amizade de {0}: espera pela resposta.",
        "You already asked {0}: wait for the answer.");

    public static readonly Text FriendsTooFast = new("friends.too-fast",
        "Estás a pedir amizades depressa de mais. Espera um pouco.",
        "You are sending friend requests too fast. Wait a moment.");

    public static readonly Text FriendsNoAnswer = new("friends.no-answer",
        "{0} não respondeu ao teu pedido de amizade.",
        "{0} did not answer your friend request.");

    public static readonly Text FriendsRefused = new("friends.refused",
        "{0} recusou o teu pedido de amizade.",
        "{0} refused your friend request.");

    public static readonly Text FriendsAdded = new("friends.added",
        "{0} é agora teu amigo.",
        "{0} is now your friend.");

    public static readonly Text FriendsNoRequest = new("friends.no-request",
        "Esse pedido de amizade já não existe.",
        "That friend request no longer exists.");

    public static readonly Text FriendsNotSaved = new("friends.not-saved",
        "Não foi possível guardar a amizade. Tenta outra vez mais tarde.",
        "The friendship could not be saved. Try again later.");

    public static readonly Text BlockModeSaved = new("block-mode.not-saved",
        "Não foi possível guardar o bloqueio.",
        "The block setting could not be saved.");

    public static readonly Text StorageNotAvailable = new("storage.not-available",
        "O armazém ainda não está disponível.",
        "Storage is not available yet.");

    public static readonly Text PrivateShopNotAvailable = new("private-shop.not-available",
        "A pesquisa de lojas privadas ainda não está disponível.",
        "The private shop search is not available yet.");

    // The storage (safebox) of the account (S2-60)
    public static readonly Text StorageConflict = new("storage.conflict",
        "O armazém mudou noutro sítio: o movimento foi recusado. Abre-o outra vez.",
        "The storage changed elsewhere: the move was refused. Open it again.");

    public static readonly Text StorageOpenElsewhere = new("storage.open-elsewhere",
        "O armazém já está aberto noutra personagem da tua conta.",
        "Your storage is already open on another character of your account.");

    public static readonly Text StorageNotNow = new("storage.not-now",
        "Não podes abrir o armazém agora.",
        "You cannot open the storage now.");

    public static readonly Text StorageLocked = new("storage.locked",
        "Demasiadas palavras-passe erradas. O armazém fica bloqueado durante {0} minutos.",
        "Too many wrong passwords. The storage is locked for {0} minutes.");

    public static readonly Text StorageCannotStore = new("storage.cannot-store",
        "Este item não pode ser guardado no armazém.",
        "This item cannot be stored in the storage.");

    public static readonly Text StorageBagFull = new("storage.bag-full",
        "Não tens espaço no inventário.",
        "You have no room in your inventory.");

    public static readonly Text StorageBadPassword = new("storage.bad-password",
        "A palavra-passe do armazém tem de ter entre 1 e {0} caracteres, sem espaços.",
        "The storage password must be 1 to {0} characters, without spaces.");

    public static readonly Text StoragePasswordChanged = new("storage.password-changed",
        "A palavra-passe do armazém foi alterada.",
        "The storage password was changed.");

    public static readonly Text StorageFailed = new("storage.failed",
        "O armazém não pôde ser gravado. Tenta outra vez mais tarde.",
        "The storage could not be saved. Try again later.");

    public static readonly Text MallNotAvailable = new("mall.not-available",
        "A loja de itens ainda não está disponível.",
        "The item shop storage is not available yet.");

    public static readonly Text ShopStorageOpen = new("private-shop.storage-open",
        "Fecha o armazém antes de visitar uma loja.",
        "Close the storage before visiting a shop.");

    public static readonly Text ShopCannotOpen = new("private-shop.cannot-open",
        "Não podes abrir uma loja agora.",
        "You cannot open a shop now.");

    public static readonly Text ShopDaysUnavailable = new("private-shop.days",
        "As lojas que ficam abertas offline ainda não estão disponíveis.",
        "Shops that stay open offline are not available yet.");

    public static readonly Text ShopChequeUnavailable = new("private-shop.cheque",
        "Os preços em cheques ainda não estão disponíveis.",
        "Prices in cheques are not available yet.");

    public static readonly Text ShopBadItemCount = new("private-shop.item-count",
        "Uma loja tem de ter entre 1 e {0} itens.",
        "A shop must have between 1 and {0} items.");

    public static readonly Text ShopBadSign = new("private-shop.sign",
        "O nome da loja não é válido: usa até 32 caracteres, sem códigos de texto.",
        "The shop name is not valid: use up to 32 characters, with no text codes.");

    public static readonly Text ShopNeedsItem = new("private-shop.needs-item",
        "Precisas de um item especial para abrir uma loja.",
        "You need a special item to open a shop.");

    public static readonly Text ShopBadItem = new("private-shop.bad-item",
        "A loja tem um item que não está no teu inventário.",
        "The shop has an item that is not in your inventory.");

    public static readonly Text ShopItemHeld = new("private-shop.item-held",
        "Um dos itens está em uso e não pode ser vendido agora.",
        "One of the items is in use and cannot be sold now.");

    public static readonly Text ShopItemNotAllowed = new("private-shop.item-not-allowed",
        "Um dos itens não pode ser vendido numa loja.",
        "One of the items cannot be sold in a shop.");

    public static readonly Text ShopBadPrice = new("private-shop.price",
        "Cada item precisa de um preço válido, acima de 0 e abaixo do limite de yang.",
        "Each item needs a valid price, above 0 and below the yang limit.");

    public static readonly Text ShopTooRich = new("private-shop.too-rich",
        "Com estes preços ficarias com demasiado yang.",
        "With these prices you would hold too much yang.");

    public static readonly Text ShopTooFast = new("private-shop.too-fast",
        "Estás a abrir lojas depressa de mais. Espera um pouco.",
        "You are opening shops too fast. Wait a moment.");

    public static readonly Text ShopTooFar = new("private-shop.too-far",
        "Estás demasiado longe da loja.",
        "You are too far from the shop.");

    public static readonly Text ShopCantBuyNow = new("private-shop.cant-buy",
        "Não podes comprar este item agora.",
        "You cannot buy this item now.");

    public static readonly Text ShopChanged = new("private-shop.changed",
        "A loja mudou. Abre-a outra vez para veres os preços de agora.",
        "The shop changed. Open it again to see the current prices.");

    public static readonly Text ShopSold = new("private-shop.sold",
        "Vendeste um item por {0} yang.",
        "You sold an item for {0} yang.");

    public static readonly Text ShopBought = new("private-shop.bought",
        "Compraste um item por {0} yang.",
        "You bought an item for {0} yang.");

    public static readonly Text ShopSoldOut = new("private-shop.sold-out",
        "Vendeste tudo: a loja fechou.",
        "You sold everything: the shop is closed.");

    public static readonly Text ShopClosedUnsafe = new("private-shop.closed-unsafe",
        "A loja fechou porque os itens mudaram.",
        "The shop closed because the items changed.");

    // Duels by /pvp (S2-53)
    public static readonly Text PvpNotFound = new("pvp.not-found",
        "Jogador não encontrado.",
        "Player not found.");

    public static readonly Text PvpTooFar = new("pvp.too-far",
        "{0} está longe de mais para um duelo: tem de estar no mesmo mapa e à vista.",
        "{0} is too far away for a duel: they must be on the same map and in view.");

    public static readonly Text PvpSameParty = new("pvp.same-party",
        "Não podes desafiar {0} para um duelo: estão no mesmo grupo.",
        "You cannot challenge {0} to a duel: you are in the same party.");

    public static readonly Text PvpTargetBusy = new("pvp.target-busy",
        "Já desafiaste {0} há pouco. Tenta outra vez daqui a pouco.",
        "You challenged {0} a moment ago. Try again in a moment.");

    public static readonly Text PvpAskerBusy = new("pvp.asker-busy",
        "Aguarda alguns segundos antes de desafiar outra vez.",
        "Wait a few seconds before challenging again.");

    public static readonly Text PvpTooMany = new("pvp.too-many",
        "Já tens {0} desafios à espera de resposta. Aguarda ou retira um com /pvp_refuse.",
        "You already have {0} challenges waiting for an answer. Wait, or take one back with /pvp_refuse.");

    public static readonly Text PvpBlocked = new("pvp.blocked",
        "{0} não aceita duelos.",
        "{0} takes no duels.");

    public static readonly Text PvpBlockOn = new("pvp.block-on",
        "Já não recebes desafios para duelos. /pvp_block volta a ativá-los.",
        "You no longer get duel challenges. /pvp_block turns them back on.");

    public static readonly Text PvpBlockOff = new("pvp.block-off",
        "Voltas a receber desafios para duelos.",
        "You get duel challenges again.");

    public static readonly Text PvpAlreadyAsked = new("pvp.already-asked",
        "Já desafiaste {0}. Aguarda a resposta.",
        "You already challenged {0}. Wait for the answer.");

    public static readonly Text PvpChallenged = new("pvp.challenged",
        "{0} desafiou-te para um duelo. Usa /pvp {0} para aceitar ou /pvp_refuse {0} para recusar. O pedido expira em {1} segundos.",
        "{0} challenged you to a duel. Use /pvp {0} to accept or /pvp_refuse {0} to refuse. The request expires in {1} seconds.");

    public static readonly Text PvpChallengeSent = new("pvp.challenge-sent",
        "Desafiaste {0} para um duelo.",
        "You challenged {0} to a duel.");

    public static readonly Text PvpStarted = new("pvp.started",
        "O duelo com {0} começou!",
        "The duel with {0} has begun!");

    public static readonly Text PvpRefused = new("pvp.refused",
        "{0} recusou o teu desafio.",
        "{0} refused your challenge.");

    public static readonly Text PvpRefusedYou = new("pvp.refused-you",
        "Recusaste o desafio de {0}.",
        "You refused the challenge of {0}.");

    public static readonly Text PvpWithdrawn = new("pvp.withdrawn",
        "{0} retirou o desafio.",
        "{0} withdrew the challenge.");

    public static readonly Text PvpWithdrawnYou = new("pvp.withdrawn-you",
        "Retiraste o desafio a {0}.",
        "You withdrew your challenge to {0}.");

    public static readonly Text PvpNothingToRefuse = new("pvp.nothing-to-refuse",
        "Não há nenhum desafio pendente com {0}.",
        "There is no waiting challenge with {0}.");

    public static readonly Text PvpExpired = new("pvp.expired",
        "O desafio com {0} expirou.",
        "The challenge with {0} expired.");
    // The guild manager: founding a guild and disbanding it (dialogue and the chat lines after the name window)
    public static readonly Text GuildManagerHello = new("guild.manager.hello",
        "Sou o responsável pelas guilds desta aldeia.\nFundar uma guild exige nível {0} e {1} Yang.",
        "I look after the guilds of this village.\nFounding a guild takes level {0} and {1} Yang.");

    public static readonly Text GuildChoiceFound = new("guild.choice.found", "Fundar uma guild", "Found a guild");
    public static readonly Text GuildChoiceDisband = new("guild.choice.disband", "Dissolver a minha guild", "Disband my guild");
    public static readonly Text GuildChoiceClose = new("guild.choice.close", "Fechar", "Close");
    public static readonly Text GuildChoiceContinue = new("guild.choice.continue", "Continuar", "Continue");
    public static readonly Text GuildChoiceCancel = new("guild.choice.cancel", "Cancelar", "Cancel");
    public static readonly Text GuildChoiceDisbandYes = new("guild.choice.disband-yes", "Dissolver", "Disband");

    public static readonly Text GuildFoundAsk = new("guild.found.ask",
        "Vais pagar {0} Yang.\nA seguir, escolhe o nome da guild na janela que se abre.",
        "You will pay {0} Yang.\nNext, choose the guild's name in the window that opens.");

    public static readonly Text GuildFoundInGuild = new("guild.found.in-guild",
        "Já pertences a uma guild.", "You are in a guild already.");

    public static readonly Text GuildFoundLevel = new("guild.found.level",
        "Precisas de nível {0} para fundar uma guild.", "You need level {0} to found a guild.");

    public static readonly Text GuildFoundGold = new("guild.found.gold",
        "Precisas de {0} Yang para fundar uma guild.", "You need {0} Yang to found a guild.");

    public static readonly Text GuildFoundWithdrawn = new("guild.found.withdrawn",
        "[Guild] Quem saiu de uma guild não pode fundar outra durante {0} dia(s).",
        "[Guild] After leaving a guild you cannot found one for {0} day(s).");

    public static readonly Text GuildFoundDisbanded = new("guild.found.disbanded",
        "[Guild] Quem dissolveu uma guild não pode fundar outra durante {0} dia(s).",
        "[Guild] After disbanding a guild you cannot found one for {0} day(s).");

    public static readonly Text GuildFoundNameInvalid = new("guild.found.name-invalid",
        "[Guild] O nome deve ter entre {0} e {1} letras ou algarismos, sem acentos nem espaços.",
        "[Guild] The name must have {0} to {1} letters or digits, with no accents or spaces.");

    public static readonly Text GuildFoundNameTaken = new("guild.found.name-taken",
        "[Guild] Já existe uma guild com esse nome.", "[Guild] A guild with that name exists already.");

    public static readonly Text GuildFoundFailed = new("guild.found.failed",
        "[Guild] Não foi possível fundar a guild. Não pagaste nada.",
        "[Guild] The guild could not be founded. You paid nothing.");

    public static readonly Text GuildFoundBusy = new("guild.found.busy",
        "[Guild] Não podes fundar uma guild durante uma troca ou numa loja.",
        "[Guild] You cannot found a guild during a trade or in a shop.");

    public static readonly Text GuildFounded = new("guild.found.done",
        "[Guild] A guild {0} foi fundada. És o líder.", "[Guild] The guild {0} was founded. You are its leader.");

    public static readonly Text GuildDisbandNotLeader = new("guild.disband.not-leader",
        "Só o líder pode dissolver a guild.", "Only the leader can disband the guild.");

    public static readonly Text GuildNotMember = new("guild.not-member",
        "Já não pertences a essa guild.", "You are no longer in that guild.");

    public static readonly Text GuildDisbandNoGuild = new("guild.disband.no-guild",
        "Não pertences a nenhuma guild.", "You are not in a guild.");

    public static readonly Text GuildDisbandAsk = new("guild.disband.ask",
        "Dissolver a guild {0}?\nOs membros saem e ninguém pode fundar ou entrar noutra guild durante {1} dia(s).",
        "Disband the guild {0}?\nThe members leave and nobody can found or join a guild for {1} day(s).");

    public static readonly Text GuildDisbanded = new("guild.disband.done",
        "[Guild] A guild {0} foi dissolvida.", "[Guild] The guild {0} was disbanded.");

    public static readonly Text WarNoGuild = new("war.no-guild",
        "Não pertences a nenhuma guild.",
        "You are not in a guild.");

    public static readonly Text WarNotLeader = new("war.not-leader",
        "Só o líder da guild pode declarar guerra ou responder a uma declaração.",
        "Only the guild leader can declare a war or answer a declaration.");

    public static readonly Text WarTypeUnavailable = new("war.type-unavailable",
        "Esse tipo de guerra ainda não está disponível.",
        "That kind of war is not available yet.");

    public static readonly Text WarOwnBusy = new("war.own-busy",
        "A tua guild já está numa guerra.",
        "Your guild is already in a war.");

    public static readonly Text WarUnknownGuild = new("war.unknown-guild",
        "Não existe nenhuma guild chamada {0}.",
        "There is no guild called {0}.");

    public static readonly Text WarSelf = new("war.self",
        "Não podes declarar guerra à tua própria guild.",
        "You cannot declare war on your own guild.");

    public static readonly Text WarTargetBusy = new("war.target-busy",
        "A guild {0} já está noutra guerra.",
        "The guild {0} is already in another war.");

    public static readonly Text WarAlready = new("war.already",
        "Já existe uma guerra declarada entre as duas guilds.",
        "There is already a war declared between the two guilds.");

    public static readonly Text WarCooldown = new("war.cooldown",
        "Tens de esperar {0} minuto(s) antes de declarar guerra a {1} outra vez.",
        "Wait {0} minute(s) before declaring war on {1} again.");

    public static readonly Text WarCannotFightOwn = new("war.cannot-fight-own",
        "A tua guild precisa de pelo menos {0} membros e de pontos de classificação para fazer guerra.",
        "Your guild needs at least {0} members and ladder points to fight a war.");

    public static readonly Text WarCannotFightTheirs = new("war.cannot-fight-theirs",
        "A guild {0} precisa de pelo menos {1} membros e de pontos de classificação para fazer guerra.",
        "The guild {0} needs at least {1} members and ladder points to fight a war.");

    public static readonly Text WarLeaderOffline = new("war.leader-offline",
        "O líder da guild {0} não está online.",
        "The leader of the guild {0} is not online.");

    public static readonly Text WarDeclared = new("war.declared",
        "Declaraste guerra à guild {0}. À espera da resposta.",
        "You declared war on the guild {0}. Waiting for the answer.");

    public static readonly Text WarAsked = new("war.asked",
        "A guild {0} declarou-te guerra.",
        "The guild {0} declared war on you.");

    public static readonly Text WarNoDeclaration = new("war.no-declaration",
        "A guild {0} não te declarou guerra.",
        "The guild {0} did not declare war on you.");

    public static readonly Text WarRefusedBy = new("war.refused-by",
        "A guild {0} recusou a guerra.",
        "The guild {0} refused the war.");

    public static readonly Text WarRefused = new("war.refused",
        "Recusaste a guerra da guild {0}.",
        "You refused the war of the guild {0}.");

    public static readonly Text WarExpired = new("war.expired",
        "A declaração de guerra entre {0} e {1} expirou sem resposta.",
        "The war declaration between {0} and {1} ran out without an answer.");

    public static readonly Text WarAccepted = new("war.accepted",
        "A guerra entre {0} e {1} começa dentro de {2} segundo(s).",
        "The war between {0} and {1} starts in {2} second(s).");

    public static readonly Text WarCancelled = new("war.cancelled",
        "A guerra entre {0} e {1} foi cancelada: uma das guilds já não pode lutar.",
        "The war between {0} and {1} was cancelled: one of the guilds can no longer fight.");

    public static readonly Text WarStarted = new("war.started",
        "A guerra contra a guild {0} começou! Dura {1} minuto(s).",
        "The war against the guild {0} started! It lasts {1} minute(s).");

    public static readonly Text WarWon = new("war.won",
        "A tua guild ganhou a guerra contra {0}: {1} a {2}.",
        "Your guild won the war against {0}: {1} to {2}.");

    public static readonly Text WarLost = new("war.lost",
        "A tua guild perdeu a guerra contra {0}: {1} a {2}.",
        "Your guild lost the war against {0}: {1} to {2}.");

    public static readonly Text WarDraw = new("war.draw",
        "A guerra contra {0} acabou empatada: {1} a {2}.",
        "The war against {0} ended in a draw: {1} to {2}.");

    public static readonly Text WarLadder = new("war.ladder",
        "Pontos de classificação da guild: {0}.",
        "Guild ladder points: {0}.");

    public static readonly Text WarGone = new("war.gone",
        "A guild {0} deixou de existir: a guerra terminou.",
        "The guild {0} no longer exists: the war is over.");

    public static readonly Text WarFailed = new("war.failed",
        "Não foi possível tratar da guerra agora. Tenta outra vez mais tarde.",
        "The war could not be handled now. Try again later.");

    public static readonly Text WarBusyNow = new("war.busy-now",
        "Aguarda: a tua guild está a tratar de outra guerra.",
        "Wait: your guild is handling another war.");

    public static readonly Text WarTooFast = new("war.too-fast",
        "Aguarda um momento antes do próximo comando de guerra.",
        "Wait a moment before the next war command.");

    public static readonly Text WarAskedTooMuch = new("war.asked-too-much",
        "A guild {0} já tem pedidos de guerra a esperar resposta. Tenta mais tarde.",
        "The guild {0} already has war requests waiting for an answer. Try later.");

    public static readonly Text WarInviteAtWar = new("war.invite-at-war",
        "A guild está em guerra e não pode convidar nem receber membros.",
        "The guild is at war and can neither invite nor take in members.");

    public static readonly Text WarInviteBlocked = new("war.invite-blocked",
        "Esse jogador não aceita convites de guild.",
        "That player does not accept guild invites.");

    public static readonly Text WarDisbandAtWar = new("war.disband-at-war",
        "Não podes dissolver a guild enquanto ela está em guerra.",
        "You cannot disband the guild while it is at war.");
}
