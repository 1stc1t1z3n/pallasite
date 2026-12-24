namespace Pallasite.Game.Quest;

/// <summary>Set once the quests from files were checked and their drops bound to their owners: what looks at the bound items (the market's end job) waits for it</summary>
internal sealed class QuestBinding
{
    private volatile bool _done;

    public bool Done => _done;

    public void Set() => _done = true;
}
