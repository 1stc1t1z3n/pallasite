using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The windows of the items of the seventh and eighth skills (docs/design/combat/ward-and-boost.md). It listens to nothing; its state keeps the skill
/// points put into the two, for the removing scroll
/// </summary>
[Quest("ward_and_boost")]
internal sealed class WardAndBoostQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    internal QuestState Flags => State;

    public override void Init()
    {
    }

    /// <summary>One of the choices, or -1 when he closed the window</summary>
    internal async Task<int> PickAsync(string question, params string[] choices)
    {
        Text(question);
        var chosen = await ChoiceAsync(false, [.. choices, Say(Texts.Quests.Close)]);
        Done(true);
        return chosen < choices.Length ? chosen : -1;
    }

    internal string Word(Text text) => Say(text);
}
