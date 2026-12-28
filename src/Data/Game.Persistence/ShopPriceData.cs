namespace Pallasite.Game.Persistence;

/// <summary>The yang of one piece of an item in the last shops of a character</summary>
public readonly record struct ShopPriceData(uint ItemId, uint Price);
