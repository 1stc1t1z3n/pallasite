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

    /// <summary>
    /// <see cref="AddAsync(IReadOnlyCollection{ScoreChange}, CancellationToken)"/> and, in the same transaction, the <paramref name="entries"/> put at the
    /// head of the lists of recent entries of their characters (the oldest beyond <see cref="ScoreEntry.Keep"/> of a character and list are deleted).
    /// A result, its points, its streak and its entry are one unit: all of them are written or none
    /// </summary>
    Task<bool> AddAsync(IReadOnlyCollection<ScoreChange> changes, IReadOnlyCollection<ScoreEntry> entries, CancellationToken token = default);

    /// <summary>The recent entries of a character in a list, the newest first (at most <see cref="ScoreEntry.Keep"/>); the other character's name and level are read from the characters, and are empty when it was deleted</summary>
    Task<IReadOnlyList<ScoreRecord>> RecentAsync(uint playerId, string list, CancellationToken token = default);

    /// <summary>The numbers of a character by list; a list where it has none is not there</summary>
    Task<IReadOnlyDictionary<string, int>> GetAsync(uint playerId, CancellationToken token = default);

    /// <summary>The best of a list. Characters of the staff and of banned accounts are not in it. Not cached: keep the answer for a while</summary>
    Task<IReadOnlyList<ScoreLine>> TopAsync(ScoreQuery query, CancellationToken token = default);
}

/// <summary>What a <see cref="ScoreChange"/> does to the number: adds to it, sets it, or raises it to the number of another list</summary>
public enum ScoreOp : byte
{
    Add,
    Set,
    RaiseTo,
}

/// <summary>Adds <paramref name="Add"/> to the number, which stays from 0 to <see cref="MaxValue"/>; or, by <paramref name="Op"/>, sets it or raises it (see <see cref="SetTo"/> and <see cref="RaiseTo"/>)</summary>
/// <param name="List">One of the lists of the feature</param>
/// <param name="PlayerId">The character, in the game or not</param>
/// <param name="Add">From -<see cref="MaxValue"/> to <see cref="MaxValue"/> (with <see cref="ScoreOp.Set"/>: the number to set, from 0)</param>
/// <param name="Start">What a character with no number in the list has before this change</param>
/// <param name="Op">What the change does</param>
/// <param name="From">With <see cref="ScoreOp.RaiseTo"/>: the list whose number, after the other changes of the call, the number is raised to if it is smaller</param>
public readonly record struct ScoreChange(string List, uint PlayerId, int Add, int Start = 0, ScoreOp Op = ScoreOp.Add, string? From = null)
{
    /// <summary>The number becomes <paramref name="value"/> (0 ends a streak)</summary>
    public static ScoreChange SetTo(string list, uint playerId, int value) => new(list, playerId, value, 0, ScoreOp.Set);

    /// <summary>The number becomes the number of the list <paramref name="from"/> of the same character, if that is more (a best streak); the other changes of the call count first</summary>
    public static ScoreChange RaiseTo(string list, uint playerId, string from) => new(list, playerId, 0, 0, ScoreOp.RaiseTo, from);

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
/// <param name="Class">The character's class, read from the character</param>
/// <param name="Guild">The name of his guild, read from the guilds; empty with none</param>
public readonly record struct ScoreLine(int Rank, uint PlayerId, string Name, byte Level, int Value, byte Class = 0, string Guild = "");

/// <summary>An entry of a list of recent ones: what happened to <paramref name="PlayerId"/> with <paramref name="OtherId"/> (the opponent of a match), its points and its outcome code (the feature's: the arena has 0 won, 1 lost, 2 drawn)</summary>
public readonly record struct ScoreEntry(string List, uint PlayerId, uint OtherId, int Points, byte Outcome)
{
    /// <summary>How many entries a character keeps in a list: the newest</summary>
    public const int Keep = 10;
}

/// <summary>A recent entry as <see cref="IScores.RecentAsync"/> gives it; the name and the level of the other character are empty and 0 when it is gone</summary>
public readonly record struct ScoreRecord(DateTime At, uint OtherId, string OtherName, byte OtherLevel, int Points, byte Outcome);
