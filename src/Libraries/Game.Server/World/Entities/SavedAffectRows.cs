namespace Pallasite.Game.World.Entities;

/// <summary>
/// The numbers that are taken among the types of the saved affect rows. Real affects are skill numbers and the classic affect numbers, all far
/// below these. Some rows are no affect at all: only the save and the load know them. These numbers are in databases, so they do not change.
/// </summary>
internal static class SavedAffectRows
{
    /// <summary>The affect a staff command gives: this plus the apply type (a byte), so 0xFE00 to 0xFEFF. An affect like any other</summary>
    public const uint Command = 0xFE00;

    /// <summary>The player's mark of the scroll of return: a row the client never sees</summary>
    public const uint Mark = 0xFF00;

    /// <summary>The ticket of a hired horse that is running (<see cref="Pallasite.API.Core.Models.AffectData.Duration"/>: the seconds left)</summary>
    public const uint HiredHorse = 0xFF01;

    /// <summary>The guild that gave the effects of its skills saved beside it (<see cref="Pallasite.API.Core.Models.AffectData.Value"/>)</summary>
    public const uint GuildOfEffects = 0xFF02;

    /// <summary>When the next Fruit of Life may be eaten (<see cref="Pallasite.API.Core.Models.AffectData.Value"/>: unix seconds): a row the client never sees</summary>
    public const uint FruitOfLife = 0xFF03;

    /// <summary>This and up: the waits of the skills, one row for each skill number</summary>
    public const uint CooldownBase = 0x10000;
}
