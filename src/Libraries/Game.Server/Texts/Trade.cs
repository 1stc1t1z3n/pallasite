using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Trades between players; {0} is always a player's name</summary>
    public static class Trade
    {
        public static readonly Text StillSaving = new("trade.still-saving",
            "A troca ainda está a ser guardada. Tenta outra vez daqui a pouco.",
            "The trade is still being saved. Try again in a moment.");

        public static readonly Text CannotTradeNow = new("trade.cannot-trade-now",
            "Não podes trocar agora.",
            "You cannot trade right now.");

        public static readonly Text OtherCannotTradeNow = new("trade.other-cannot-trade-now",
            "{0} não pode trocar agora.",
            "{0} cannot trade right now.");

        public static readonly Text TooFar = new("trade.too-far",
            "Estás demasiado longe para trocar.",
            "You are too far away to trade.");

        public static readonly Text WaitBeforeNext = new("trade.wait-before-next",
            "Espera um segundo antes de abrir outra troca.",
            "Wait a second before opening another trade.");

        public static readonly Text OtherBusy = new("trade.other-busy",
            "{0} já está a trocar com outra pessoa.",
            "{0} is already trading with someone else.");

        public static readonly Text ItemInUse = new("trade.item-in-use",
            "Este item está em uso e não pode ser trocado agora.",
            "This item is in use and cannot be traded right now.");

        public static readonly Text ItemNotTradable = new("trade.item-not-tradable",
            "Este item não pode ser trocado.",
            "This item cannot be traded.");

        public static readonly Text ItemDoesNotFit = new("trade.item-does-not-fit",
            "O item não cabe nesse lugar da janela de troca.",
            "The item does not fit in that slot of the trade window.");

        public static readonly Text NotThatMuchYang = new("trade.not-that-much-yang",
            "Não tens esse yang.",
            "You do not have that much yang.");

        public static readonly Text TooMuchYang = new("trade.too-much-yang",
            "{0} ficaria com demasiado yang.",
            "{0} would have too much yang.");

        public static readonly Text Changed = new("trade.changed",
            "{0} alterou a troca. As aceitações foram anuladas.",
            "{0} changed the trade. The acceptances were reset.");

        public static readonly Text Cancelled = new("trade.cancelled",
            "A troca foi cancelada.",
            "The trade was cancelled.");

        public static readonly Text CancelledBy = new("trade.cancelled-by",
            "{0} cancelou a troca.",
            "{0} cancelled the trade.");

        public static readonly Text CancelledDied = new("trade.cancelled-died",
            "A troca foi cancelada: {0} morreu.",
            "The trade was cancelled: {0} died.");

        public static readonly Text CancelledLeft = new("trade.cancelled-left",
            "A troca foi cancelada: {0} saiu.",
            "The trade was cancelled: {0} left.");

        public static readonly Text CancelledTooFar = new("trade.cancelled-too-far",
            "A troca foi cancelada: estão demasiado afastados.",
            "The trade was cancelled: you are too far apart.");

        public static readonly Text CancelledCannotTrade = new("trade.cancelled-cannot-trade",
            "A troca foi cancelada: {0} já não pode trocar.",
            "The trade was cancelled: {0} can no longer trade.");

        public static readonly Text CancelledItemChanged = new("trade.cancelled-item-changed",
            "A troca foi cancelada: um item de {0} mudou.",
            "The trade was cancelled: an item of {0} changed.");

        public static readonly Text CancelledYangGone = new("trade.cancelled-yang-gone",
            "A troca foi cancelada: {0} já não tem o yang oferecido.",
            "The trade was cancelled: {0} no longer has the yang offered.");

        public static readonly Text CancelledTooMuchYang = new("trade.cancelled-too-much-yang",
            "A troca foi cancelada: {0} ficaria com demasiado yang.",
            "The trade was cancelled: {0} would have too much yang.");

        public static readonly Text Done = new("trade.done",
            "Troca concluída com {0}.",
            "Trade completed with {0}.");

        public static readonly Text RefusedOn = new("trade.refuse-on",
            "Recusas trocas: ninguém te pode abrir uma janela de troca.",
            "You refuse trades: nobody can open a trade window with you.");

        public static readonly Text RefusedOff = new("trade.refuse-off",
            "Voltas a aceitar trocas.",
            "You accept trades again.");

        public static readonly Text RefusedBy = new("trade.refused-by",
            "{0} não aceita trocas.",
            "{0} does not accept trades.");

        public static readonly Text NoSpace = new("trade.no-space",
            "A troca continua aberta: {0} não tem espaço no inventário. Tirem itens ou libertem espaço e aceitem de novo.",
            "The trade stays open: {0} has no room in the inventory. Take items out or make room, and accept again.");
    }
}
