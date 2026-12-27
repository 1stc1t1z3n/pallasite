using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Quest;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Quest;

/// <summary>The answer to a question the server puts to a player (<see cref="InternalQuest.AskAsync"/>)</summary>
public enum QuestionAnswer : byte
{
    Yes,
    No,

    /// <summary>A refusal that lasts: no more questions of this kind</summary>
    Never,
}

[Quest]
public class InternalQuest : Quest
{
    public InternalQuest(QuestState state, IPlayerEntity player) : base(state, player)
    {
    }

    public override void Init()
    {
    }

    private TaskCompletionSource<byte>? _asking;

    /// <summary>A question of the server itself (<see cref="AskAsync"/>, the dungeon's entry) is open. The menu of a person's events is not one: a click on a person ends it</summary>
    public bool AskedByServer => _asking is not null && ReferenceEquals(_asking, PendingChoice);

    /// <summary>
    /// The menu of a person with several events, and a last choice that closes it: the client answers Esc with the last one, so it
    /// must be a way out. The index of the close is the number of events.
    /// </summary>
    public async Task<byte> SelectQuestAsync(IEnumerable<string> events)
    {
        Text(Texts.Quests.MenuGreeting); // a page of nothing but buttons reads as broken
        return await ChoiceAsync(false, [.. events, Say(Texts.Quests.Close)]);
    }

    /// <summary>
    /// A question of the server to the player: yes, no and, where given, a refusal that lasts. Null if <see cref="CloseAsk"/> cancelled it.
    /// The plain no is always the last option: the client answers Esc with the last one, the same packet as a click on it, so closing the
    /// window must never be more than a no
    /// </summary>
    public async Task<QuestionAnswer?> AskAsync(IEnumerable<string> lines, string yes, string no, string? never = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var line in lines) Text(line);
        try
        {
            var asking = never is null ? ChoiceAsync(false, yes, no) : ChoiceAsync(false, yes, never, no);
            _asking = PendingChoice; // set by ChoiceAsync before its first await
            var chosen = await asking;
            return chosen == 0 ? QuestionAnswer.Yes : never is not null && chosen == 1 ? QuestionAnswer.Never : QuestionAnswer.No;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Cancels a question that waits, and closes its window</summary>
    public void CloseAsk()
    {
        // only the question that was asked: it may have been answered, and the menu of several people may be open on this quest by now
        if (_asking is null || !ReferenceEquals(_asking, PendingChoice)) return;
        Cancel();
        EndQuest();
    }

    public void EndQuest()
    {
        SetSkin(QuestSkin.NO_WINDOW);
        Done();
    }
}