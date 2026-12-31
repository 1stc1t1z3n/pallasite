using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Refined ore in jewellery (docs/design/items/ore-in-jewellery.md)</summary>
    public static class Jewellery
    {
        public static readonly Text NotJewellery = new("jewellery.not-jewellery",
            "Isto só se usa em pulseiras, colares e brincos.",
            "This is only for bracelets, necklaces and earrings.");

        public static readonly Text TakeOffFirst = new("jewellery.take-off",
            "Tira primeiro a peça.",
            "Take the piece off first.");

        public static readonly Text AllPlacesOpen = new("jewellery.all-open",
            "A peça já tem os três encaixes abertos.",
            "The piece already has all three places open.");

        public static readonly Text PlaceOpened = new("jewellery.opened",
            "Abriste um encaixe.",
            "You opened a place.");

        public static readonly Text PlaceFailed = new("jewellery.open-failed",
            "O diamante partiu-se e nada mudou.",
            "The diamond broke and nothing changed.");

        public static readonly Text NoOpenPlace = new("jewellery.no-place",
            "A peça não tem nenhum encaixe livre.",
            "The piece has no free place.");

        public static readonly Text Full = new("jewellery.full",
            "A peça já tem três minérios.",
            "The piece already holds three ores.");

        public static readonly Text WrongOre = new("jewellery.wrong-ore",
            "Este minério não serve nesta peça.",
            "This ore does not fit this piece.");

        public static readonly Text OreIn = new("jewellery.ore-in",
            "O minério ficou encaixado.",
            "The ore is set.");

        public static readonly Text OreFailed = new("jewellery.ore-failed",
            "O minério partiu-se.",
            "The ore broke.");

        public static readonly Text Bound = new("jewellery.bound",
            "Um item ligado a ti não serve numa peça que pode ser trocada.",
            "A bound item cannot be used on a piece that can be traded.");

        public static readonly Text OreSpent = new("jewellery.ore-spent",
            "Um minério de {0} gastou-se.",
            "An ore in {0} is used up.");
    }
}
