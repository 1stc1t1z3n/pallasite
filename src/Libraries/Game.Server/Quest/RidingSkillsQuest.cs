using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Quest;

/// <summary>
/// Holds the riding skills' two numbers as flags of its own, saved with the quest state: <c>points</c> (the riding points not spent yet) and <c>next</c>
/// (the unix second before which no manual is read again). It listens to nothing.
/// </summary>
[Quest("riding_skills")]
internal sealed class RidingSkillsQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    internal QuestState Flags => State;

    public override void Init()
    {
    }
}
