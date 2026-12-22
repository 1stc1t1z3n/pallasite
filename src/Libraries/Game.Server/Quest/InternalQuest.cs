using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Quest;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Quest;

[Quest]
public class InternalQuest : Quest
{
    public InternalQuest(QuestState state, IPlayerEntity player) : base(state, player)
    {
    }

    public override void Init()
    {
    }

    public async Task<byte> SelectQuestAsync(IEnumerable<string> events)
    {
        return await ChoiceAsync(false, events.ToArray());
    }

    public void EndQuest()
    {
        SetSkin(QuestSkin.NO_WINDOW);
        Done();
    }
}