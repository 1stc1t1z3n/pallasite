namespace Pallasite.Game.Quest;

/// <summary>
/// The monsters of the first quests come in two kinds that look the same (101 and 171 are both a wild dog). For every quest they are one monster:
/// a kill of either counts, and either drops what the quest drops. The pairs are in this one place; a quest names the first kind.
/// </summary>
public static class MonsterKinds
{
    /// <summary>The first kind of each second kind</summary>
    private static readonly Dictionary<uint, uint> FirstOf = new()
    {
        [171] = 101, [172] = 102, [173] = 103, [174] = 104, [175] = 105, [176] = 106, [177] = 107, [179] = 109,
    };

    /// <summary>The kind a quest names: the id itself, or the first kind when it is the second of a pair</summary>
    public static uint Of(uint monster) => FirstOf.TryGetValue(monster, out var first) ? first : monster;
}
