namespace Pallasite.Game.Marriages;

/// <summary>What the couple switched on in their hall</summary>
[Flags]
internal enum WeddingMood : byte
{
    None = 0,
    Music = 1,
    Night = 2,
    Snow = 4,
}
