using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The window of the Skill Reset Document (docs/design/items/skill-reset-document.md): which skill, and two questions. It listens to nothing; its
/// state keeps the promise a reset leaves (<c>master</c>: the next skill raised to 17 with a point is a Master)
/// </summary>
[Quest("skill_reset")]
internal sealed class SkillResetQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    internal QuestState Flags => State;

    public override void Init()
    {
    }

    internal async Task AskAsync(ItemInstance document)
    {
        if (Player is not PlayerEntity p || p.Skills is not PlayerSkills skills) return;
        var known = skills.Forgettable();
        if (known.Count == 0)
        {
            p.SendText(Texts.Skills.NothingToReset);
            return;
        }

        Text(Texts.Skills.ResetWhich);
        var chosen = await ChoiceAsync(false, [.. known.Select(skills.NameOf), Say(Texts.Quests.Close)]);
        if (chosen >= known.Count)
        {
            Done(true);
            return;
        }

        Text(Texts.Skills.ResetSure.Format(Player.Language, skills.NameOf(known[chosen])));
        if (await ChoiceAsync(false, Say(Texts.Skills.ResetYes), Say(Texts.Quests.Close)) != 0)
        {
            Done(true);
            return;
        }

        Text(Texts.Skills.ResetForGood);
        var yes = await ChoiceAsync(false, Say(Texts.Skills.ResetYes), Say(Texts.Quests.Close));
        Done(true);
        if (yes == 0) await p.ResetSkillWithAsync(document, known[chosen]);
    }
}
