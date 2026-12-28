using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Dungeons;

/// <summary>The guards of the dungeons of the data folder: what a click on an NPC asks first</summary>
public interface IDungeonGuards
{
    /// <summary>True when the NPC is the guard of a dungeon and the click was taken (no quest is looked for then)</summary>
    bool Talks(IEntity npc, IPlayerEntity player);

    /// <summary>True when the NPC is an object of a dungeon that asks for this item and the give was taken</summary>
    bool Takes(IEntity npc, IPlayerEntity player, ItemInstance item);
}
