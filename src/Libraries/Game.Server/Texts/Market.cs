using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The player market (docs/design/player-market.md)</summary>
    public static class Market
    {
        public static readonly Text Listed = new("market.listed",
            "{0} está à venda por {1} yang, durante {2} horas. Podes retirar sem custo no primeiro minuto.",
            "{0} is on sale for {1} yang, for {2} hours. Free to withdraw in the first minute.");

        public static readonly Text Fee = new("market.fee",
            "Taxa de anúncio: {0} yang. Se vender, recebes {1}.",
            "Listing fee: {0} yang. If it sells, you receive {1}.");

        public static readonly Text Withdrawn = new("market.withdrawn",
            "{0} saiu do mercado.", "{0} is off the market.");

        public static readonly Text WithdrawnToBox = new("market.withdrawn-box",
            "{0} saiu do mercado e está na Caixa do Mercado: não tinhas espaço no inventário.",
            "{0} is off the market and in the Market Box: you had no space in the inventory.");

        public static readonly Text Ended = new("market.ended",
            "Acabou o prazo de {0}. Está na Caixa do Mercado.", "The time of {0} is over. It is in the Market Box.");

        public static readonly Text Item = new("market.item",
            "Este item não pode ser vendido no mercado.", "This item cannot be sold on the market.");

        public static readonly Text Price = new("market.price",
            "O preço tem de estar entre {0} e {1} yang.", "The price must be between {0} and {1} yang.");

        public static readonly Text Days = new("market.days",
            "Um item fica à venda 1 ou 3 dias.", "An item stays on sale for 1 or 3 days.");

        public static readonly Text Dead = new("market.dead",
            "Não podes usar o mercado enquanto estás morto.", "You cannot use the market while you are dead.");

        public static readonly Text Window = new("market.window",
            "Fecha primeiro a outra janela.", "Close the other window first.");

        public static readonly Text Busy = new("market.busy",
            "O pedido anterior ainda não acabou.", "The previous request has not finished yet.");

        public static readonly Text Level = new("market.level",
            "O mercado abre-se a partir do nível {0}.", "The market opens from level {0}.");

        public static readonly Text Full = new("market.full",
            "Já tens {0} itens à venda ou por receber.", "You already have {0} items on sale or to collect.");

        public static readonly Text TooMany = new("market.too-many",
            "Já tens {0} anúncios. Retira um primeiro.", "You already have {0} listings. Withdraw one first.");

        public static readonly Text Day = new("market.day",
            "Chegaste ao limite de hoje. Recomeça às 06:00.", "You have reached today's limit. It starts again at 06:00.");

        public static readonly Text NoYang = new("market.no-yang",
            "Não tens yang suficiente.", "You do not have enough yang.");

        public static readonly Text Space = new("market.space",
            "Não tens espaço no inventário.", "You have no space in the inventory.");

        public static readonly Text Collected = new("market.collected-item",
            "Recebeste {0} da Caixa do Mercado.", "You collected {0} from the Market Box.");

        public static readonly Text NotYours = new("market.not-yours",
            "Não tens nenhum anúncio com esse número.", "You have no listing with that number.");

        public static readonly Text Nothing = new("market.nothing",
            "Não tens nada no mercado.", "You have nothing in the market.");

        public static readonly Text NothingToCollect = new("market.nothing-to-collect",
            "Não tens nada para receber.", "You have nothing to collect.");

        /// <summary>{0}: the yang that waits in the box</summary>
        public static readonly Text PurseFull = new("market.purse-full",
            "Não podes levar mais yang contigo. Os teus {0} yang ficam à espera na Caixa do Mercado.",
            "You cannot carry more yang. Your {0} yang stay waiting in the Market Box.");

        public static readonly Text SaleLine = new("market.sale-line",
            "{0}: {1} yang, faltam {2} h", "{0}: {1} yang, {2} h left");

        public static readonly Text BoxLine = new("market.box-line",
            "{0}", "{0}");

        public static readonly Text Closed = new("market.closed",
            "O mercado está fechado por uns momentos.", "The market is closed for a moment.");

        public static readonly Text Bought = new("market.bought",
            "Compraste {0} por {1} yang.", "You bought {0} for {1} yang.");

        public static readonly Text BoughtBox = new("market.bought-box",
            "Compraste {0}. Não tinhas espaço no inventário: está na Caixa do Mercado.",
            "You bought {0}. You had no space in the inventory: it is in the Market Box.");

        public static readonly Text Sold = new("market.sold",
            "Vendeste {0} por {1} yang. Tens {2} yang na Caixa do Mercado.",
            "You sold {0} for {1} yang. You have {2} yang in the Market Box.");

        public static readonly Text TooLate = new("market.too-late",
            "Outra pessoa foi mais rápida. Não pagaste nada.", "Somebody was faster. You paid nothing.");

        public static readonly Text Gone = new("market.gone",
            "Este item já não está à venda por esse preço. Procura outra vez.",
            "This item is no longer on sale at that price. Search again.");

        public static readonly Text YangCollected = new("market.collected",
            "Recebeste {0} yang da Caixa do Mercado.", "You collected {0} yang from the Market Box.");

        public static readonly Text BoxYang = new("market.box-yang",
            "Yang na Caixa do Mercado: {0}.", "Yang in the Market Box: {0}.");

        public static readonly Text Fight = new("market.fight",
            "Não podes usar o mercado logo depois de um combate. Espera uns segundos.",
            "You cannot use the market right after a fight. Wait a few seconds.");

        public static readonly Text Duel = new("market.duel",
            "Não podes usar o mercado durante um duelo.", "You cannot use the market during a duel.");

        public static readonly Text ReviewUsage = new("market.review-usage",
            "Uso: /market_review <conta> [dias 1-30] ou /market_review <conta> hold|release \"motivo\"",
            "Usage: /market_review <account> [days 1-30] or /market_review <account> hold|release \"reason\"");

        public static readonly Text ReviewReason = new("market.review-reason",
            "O motivo é obrigatório, com 255 letras no máximo: /market_review <conta> hold|release \"motivo\"", "A reason is required, 255 characters at most: /market_review <account> hold|release \"reason\"");

        public static readonly Text Later = new("market.later",
            "Não é possível agora. Tenta daqui a pouco.", "Not possible now. Try again in a moment.");

        public static readonly Text WarnListing = new("market.warn-listing",
            "[Mercado] Anúncio muito abaixo do normal: item {0:D}, {1} cada, normal {2}, anúncio {3:D}, conta {4}.",
            "[Market] Listing far below the usual: item {0:D}, {1} each, usual {2}, listing {3:D}, account {4}.");

        public static readonly Text WarnPrice = new("market.warn-price",
            "[Mercado] Preço fora do normal: item {0:D}, {1} cada, normal {2}, anúncio {3:D}, contas {4} e {5}.",
            "[Market] Price far from the usual: item {0:D}, {1} each, usual {2}, listing {3:D}, accounts {4} and {5}.");

        public static readonly Text WarnPair = new("market.warn-pair",
            "[Mercado] As mesmas duas contas negociaram {0} vezes hoje: {1} e {2}.",
            "[Market] The same two accounts traded {0} times today: {1} and {2}.");

        public static readonly Text ReviewBalance = new("market.review-balance",
            "Saldo do mercado: {0} yang, retido pela equipa: {1}.", "Market balance: {0} yang, held by the staff: {1}.");

        public static readonly Text ReviewHold = new("market.review-hold",
            "Retido por {0} desde {1:u}: {2}", "Held by {0} since {1:u}: {2}");

        public static readonly Text ReviewPair = new("market.review-pair",
            "{0} vendas com a conta {1} ({2} yang).", "{0} sales with account {1} ({2} yang).");

        public static readonly Text ReviewNoBalance = new("market.review-no-balance",
            "Esta conta não tem saldo no mercado.", "This account has no market balance.");

        public static readonly Text Slow = new("market.slow",
            "Espera um pouco antes de comprar outra vez.", "Wait a moment before buying again.");

        public static readonly Text Cooling = new("market.cooling",
            "Tiveste demasiados pedidos sem compra. Tenta outra vez daqui a 10 minutos.",
            "Too many requests without a purchase. Try again in 10 minutes.");

        public static readonly Text MoneyDay = new("market.money-day",
            "Chegaste ao limite de yang do mercado por hoje. Recomeça às 06:00.",
            "You reached today's yang limit for the market. It starts again at 06:00.");

        public static readonly Text Arrived = new("market.arrived",
            "Tens {0} coisa(s) e {1} yang à espera na Caixa do Mercado.",
            "You have {0} thing(s) and {1} yang waiting in the Market Box.");

        public static readonly Text Own = new("market.own",
            "Não podes comprar o que é teu.", "You cannot buy what is yours.");

        public static readonly Text Changed = new("market.changed",
            "O preço mudou. Procura outra vez.", "The price changed. Search again.");
    }
}
