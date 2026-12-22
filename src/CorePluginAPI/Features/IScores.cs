namespace Pallasite.API.Features;

/// <summary>
/// Whole numbers of a feature, one for each character in each of its lists (points, wins), in a table of the core. Ask for it in the
/// constructor of a class added with <see cref="IFeatureBuilder.Add{T}"/>: it is the one of that feature, and no call takes a name, so
/// it cannot reach the numbers of another.
/// <para>
/// They are never in memory: a character that has left, or plays on another process, gets its points all the same. They are worth
/// no yang and no items, because they are not in the write unit of the player. They go when the character is deleted.
/// </para>
/// Every call leaves the tick for the database and comes back to it after an await. The name of a list is 1 to 32 of <c>a-z 0-9 - _ .</c>
/// </summary>
public interface IScores
{
    /// <summary>
    /// All of the changes or none, in one transaction. A character that does not exist any more is left out, and the others get theirs.
    /// At most <see cref="ScoreChange.MaxChanges"/> of them, else it throws. Does not throw for the database: after three tries the log has the changes and the answer is false. A commit with no answer is
    /// not tried again, so nothing counts twice
    /// </summary>
    Task<bool> AddAsync(IReadOnlyCollection<ScoreChange> changes, CancellationToken token = default);

    /// <summary>The numbers of a character by list; a list where it has none is not there</summary>
    Task<IReadOnlyDictionary<string, int>> GetAsync(uint playerId, CancellationToken token = default);

    /// <summary>The best of a list. Characters of the staff and of banned accounts are not in it. Not cached: keep the answer for a while</summary>
    Task<IReadOnlyList<ScoreLine>> TopAsync(ScoreQuery query, CancellationToken token = default);
}

/// <summary>Adds <paramref name="Add"/> to the number, which stays from 0 to <see cref="MaxValue"/></summary>
/// <param name="List">One of the lists of the feature</param>
/// <param name="PlayerId">The character, in the game or not</param>
/// <param name="Add">From -<see cref="MaxValue"/> to <see cref="MaxValue"/></param>
/// <param name="Start">What a character with no number in the list has before this change</param>
public readonly record struct ScoreChange(string List, uint PlayerId, int Add, int Start = 0)
{
    public const int MaxValue = 1_000_000_000;

    /// <summary>The most changes in one <see cref="IScores.AddAsync"/> (a match has 4 players and a few lists)</summary>
    public const int MaxChanges = 64;
}

/// <param name="List">The list to order by</param>
/// <param name="Count">1 to <see cref="MaxCount"/></param>
/// <param name="MinLevel">Only characters of this level or above, now</param>
/// <param name="MaxLevel">Only characters of this level or below, now</param>
/// <param name="AtLeastIn">Another list, where the character needs <paramref name="AtLeast"/> to be shown (matches played)</param>
/// <param name="AtLeast">See <paramref name="AtLeastIn"/></param>
public sealed record ScoreQuery(string List, int Count, byte MinLevel = 0, byte MaxLevel = byte.MaxValue, string? AtLeastIn = null,
    int AtLeast = 0)
{
    public const int MaxCount = 100;
}

/// <summary>A line of the best of a list, the first with 1. Two with the same number are in the order of their ids</summary>
public readonly record struct ScoreLine(int Rank, uint PlayerId, string Name, byte Level, int Value);
