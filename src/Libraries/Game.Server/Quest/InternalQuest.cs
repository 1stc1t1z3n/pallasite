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

    /// <summary>A question made of lines and options: the index chosen, or null if <see cref="CloseAsk"/> cancelled it</summary>
    public async Task<byte?> AskAsync(IEnumerable<string> lines, params string[] options)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var line in lines) Text(line);
        try
        {
            return await ChoiceAsync(false, options);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Cancels a question that waits, and closes its window</summary>
    public void CloseAsk()
    {
        Cancel();
        EndQuest();
    }

    public void EndQuest()
    {
        SetSkin(QuestSkin.NO_WINDOW);
        Done();
    }
}