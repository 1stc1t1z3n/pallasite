using Pallasite.API.Game.World;

namespace Pallasite.Game.Dungeons;

/// <summary>The guards of the dungeons of the data folder: what a click on an NPC asks first</summary>
public interface IDungeonGuards
{
    /// <summary>True when the NPC is the guard of a dungeon and the click was taken (no quest is looked for then)</summary>
    bool Talks(IEntity npc, IPlayerEntity player);
}
