using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Quest;

/// <summary>
/// Holds the hair dye's two numbers as flags of its own, saved with the quest state: <c>color</c> (0 to 5) and <c>next</c> (the level from
/// which the hair takes a dye again). It listens to nothing.
/// </summary>
[Quest("hair_dye")]
internal sealed class HairDyeQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    internal QuestState Flags => State;

    public override void Init()
    {
    }
}
