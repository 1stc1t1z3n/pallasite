using Pallasite.API.Core.Models;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.World;

/// <summary>
/// Who a key in a bag belongs to: a dungeon's phase, or an access ground of the kingdom war. A key is a cell of the bag in memory and never a
/// row (docs/design/dungeons/dungeon-pieces.md, P2); what may be done with it, its keeper says. All on the tick
/// </summary>
internal interface IKeyKeeper
{
    /// <summary>The map the keys are of</summary>
    Map Copy { get; }

    /// <summary>Whether this character may still hold one; the sweep of the world takes it from who may not</summary>
    bool Holds(PlayerEntity player);

    /// <summary>The key goes to the ground: it fell, was dropped, or its holder began a way out from (x, y)</summary>
    void Lay(ItemInstance key, int x, int y);

    void PickKey(PlayerEntity player, GroundItem down);

    void DropKey(PlayerEntity player, ItemInstance key);

    /// <summary>Dragged onto an NPC (the caller saw that it is within reach)</summary>
    void GiveKey(PlayerEntity player, MonsterEntity target, ItemInstance key);

    /// <summary>Used with a right click</summary>
    void UseKey(PlayerEntity player, ItemInstance key);
}
