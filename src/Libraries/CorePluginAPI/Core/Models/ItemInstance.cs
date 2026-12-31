using Pallasite.API.Game.Types.Items;

namespace Pallasite.API.Core.Models;

public class ItemInstance
{
    /// <summary>Sockets per item, as the client</summary>
    public const int SOCKET_COUNT = 3;

    /// <summary>Bonuses per item, as the client</summary>
    public const int ATTRIBUTE_COUNT = 7;

    public Guid Id { get; set; }
    public uint PlayerId { get; set; }
    public uint ItemId { get; set; }
    public WindowType Window { get; set; }
    public uint Position { get; set; }
    public byte Count { get; set; }

    /// <summary>
    /// Bound to its owner (the potions of a new character): it cannot be traded, dropped, sold, stored, put in a shop or on the market, and
    /// never joins a stack that is not bound. Kept with the row
    /// </summary>
    public bool Bound { get; set; }

    /// <summary>Only in memory: the stack this item was split from when it was dropped in part (for the movement log)</summary>
    public Guid SplitFrom { get; set; }

    /// <summary>
    /// Only in memory: a key of a dungeon. It is in a bag and never a row: no writer keeps it, nothing but the dungeon uses, gives or drops it, and
    /// whoever counts the bag by item number must leave it out
    /// </summary>
    public bool IsKey { get; set; }

#pragma warning disable CA1819 // do not return arrays - fixed slots, as the item packets
    /// <summary>Always <see cref="SOCKET_COUNT"/> long</summary>
    public int[] Sockets { get; set; } = new int[SOCKET_COUNT];

    /// <summary>Always <see cref="ATTRIBUTE_COUNT"/> long; an empty slot is type 0</summary>
    public ItemAttribute[] Attributes { get; set; } = new ItemAttribute[ATTRIBUTE_COUNT];
#pragma warning restore CA1819
}

/// <summary>One bonus of an item (the client's TPlayerItemAttribute)</summary>
public readonly record struct ItemAttribute(byte Type, short Value);
