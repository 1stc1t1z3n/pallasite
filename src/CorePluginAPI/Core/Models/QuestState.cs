using System.Diagnostics.CodeAnalysis;

namespace Pallasite.API.Core.Models;

/// <summary>What the database holds of one quest of one player: its state name and its flags (QM-03)</summary>
/// <param name="QuestId">The stable id of the quest (<c>[Quest("sino_01")]</c>), not the name of its class</param>
/// <param name="State">The state name, "" for none</param>
/// <param name="Flags">The flags, never with a 0 (a flag at 0 is a flag that is not there)</param>
/// <param name="Replaces">Old ids (aliases) of the quest whose rows this one replaces: every save of the quest names them, so a
/// first save that the database refused is made good by the next</param>
public sealed record QuestStateData(string QuestId, string State, IReadOnlyList<KeyValuePair<string, int>> Flags,
    IReadOnlyList<string>? Replaces = null);

/// <summary>
/// The flags a player may hold across all of its quests. One per player, shared by the player's
/// <see cref="QuestState"/>s. Only the tick uses it.
/// </summary>
public sealed class QuestFlagBudget
{
    public int Max { get; } = QuestState.MaxFlagsPerPlayer;
    public int Used { get; internal set; }
}

/// <summary>
/// The state of one quest for one player: a state name (the step the player is at, "" before the first) and integer
/// flags by name (counters, choices, times). It is what the quest author reads and writes; every change reaches the
/// database through the write-behind queue (ADR-003) without the author doing anything, and comes back when the
/// player logs in. A flag at 0 is the same as a flag that was never set (the original's questflags work this way):
/// setting it to 0 removes it, which also frees its place in the limits.
/// <para>
/// Limits (a quest that goes over them is a bug of the quest, so it throws): names are 1 to 32 characters of
/// <c>a-z 0-9 _ .</c>; a quest holds up to <see cref="MaxFlagsPerQuest"/> flags and a player up to
/// <see cref="MaxFlagsPerPlayer"/> over all quests. Only the simulation thread (the tick) touches a state.
/// </para>
/// </summary>
public sealed class QuestState
{
    public const int MaxNameLength = 32;
    public const int MaxFlagsPerQuest = 64;
    public const int MaxFlagsPerPlayer = 1024;

    private readonly Dictionary<string, int> _flags = new(StringComparer.Ordinal);
    private readonly QuestFlagBudget _budget;

    /// <summary>A state with no quest id and a budget of its own: it is never saved (tests, quests without an id)</summary>
    public QuestState() : this("")
    {
    }

    public QuestState(string questId, QuestFlagBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(questId);
        QuestId = questId;
        _budget = budget ?? new QuestFlagBudget();
    }

    /// <summary>The stable id of the quest this state belongs to ("" for a quest without one)</summary>
    public string QuestId { get; }

    /// <summary>The state name: where the player is in the quest ("" before the first step)</summary>
    public string Name { get; private set; } = "";

    public IReadOnlyDictionary<string, int> Flags => _flags;

    public bool IsEmpty => Name.Length == 0 && _flags.Count == 0;

    /// <summary>How many times it changed: whoever keeps something worked out from it compares this</summary>
    internal int Changes { get; private set; }

    private void Tell()
    {
        Changes++;
        Changed?.Invoke(this);
    }

    /// <summary>Raised after every change (never for one that changes nothing); the player's save hooks here</summary>
    public event Action<QuestState>? Changed;

    /// <summary>Ids that start with an underscore are the server's own rows (the duel block): no quest registers one, no quest file may name one</summary>
    public static bool IsServerOwn(string? id) => id is { Length: > 0 } && id[0] == '_';

    /// <summary>Whether this is a name the state and the flags accept: 1 to 32 characters of a-z 0-9 _ .</summary>
    public static bool IsValidName([NotNullWhen(true)] string? name)
    {
        if (name is null || name.Length is 0 or > MaxNameLength)
        {
            return false;
        }

        foreach (var c in name)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Moves to the state <paramref name="name"/> ("" for none)</summary>
    public void SetName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length != 0 && !IsValidName(name))
        {
            throw new ArgumentException($"Not a valid state name: '{name}'", nameof(name));
        }

        if (Name == name) return;
        Name = name;
        Tell();
    }

    /// <summary>
    /// Moves from <paramref name="from"/> to <paramref name="to"/> only if the state is <paramref name="from"/> now:
    /// false, and nothing changes, otherwise. It is synchronous, so of two answers to the same dialog only one gets
    /// true: the one that then gives the reward (see <c>Quest.CompleteAsync</c>).
    /// </summary>
    public bool TryTransition(string from, string to)
    {
        ArgumentNullException.ThrowIfNull(from);
        if (Name != from) return false;
        SetName(to);
        return true;
    }

    /// <summary>
    /// Like <see cref="TryTransition(string,string)"/>, and the flags are set in the same step: one <see cref="Changed"/>,
    /// so whoever reads or saves the state sees the new name with its flags or neither (a flag of value 0 removes it).
    /// Nothing changes, and false comes back, if the state is not <paramref name="from"/>. Throws, and nothing changes,
    /// if a name is not valid or a limit would be passed.
    /// </summary>
    public bool TryTransition(string from, string to, params (string Flag, int Value)[] flags)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(flags);
        ArgumentNullException.ThrowIfNull(to);
        if (Name != from) return false;
        if (to.Length != 0 && !IsValidName(to))
        {
            throw new ArgumentException($"Not a valid state name: '{to}'", nameof(to));
        }

        foreach (var (flag, _) in flags)
        {
            if (!IsValidName(flag))
            {
                throw new ArgumentException($"Not a valid flag name: '{flag}'", nameof(flags));
            }
        }

        if (!Fits(flags))
        {
            throw new QuestLimitException(
                $"Quest '{QuestId}' cannot set its flags: at most {MaxFlagsPerQuest} flags per quest and {_budget.Max} per player");
        }

        foreach (var (flag, value) in flags)
        {
            if (value == 0)
            {
                if (_flags.Remove(flag)) _budget.Used--;
            }
            else
            {
                if (!_flags.ContainsKey(flag)) _budget.Used++;
                _flags[flag] = value;
            }
        }

        Name = to;
        Tell();
        return true;
    }

    /// <summary>Whether the state has room for these flags together: a payment asks before it gives anything</summary>
    internal bool Fits((string Flag, int Value)[] flags)
    {
        var added = 0;
        foreach (var (flag, value) in flags)
        {
            var had = _flags.ContainsKey(flag);
            if (!had && value != 0) added++;
            else if (had && value == 0) added--;
        }

        return added <= 0 || _flags.Count + added <= MaxFlagsPerQuest && _budget.Used + added <= _budget.Max;
    }

    /// <summary>The flag's value, <paramref name="fallback"/> (0) if it is not set</summary>
    public int GetFlag(string flag, int fallback = 0) => _flags.TryGetValue(flag, out var value) ? value : fallback;

    public bool HasFlag(string flag) => _flags.ContainsKey(flag);

    /// <summary>Sets a flag; 0 removes it. Throws if the name is not valid or a limit would be passed.</summary>
    public void SetFlag(string flag, int value)
    {
        if (!TrySetFlag(flag, value))
        {
            throw new QuestLimitException(
                $"Quest '{QuestId}' cannot set flag '{flag}': at most {MaxFlagsPerQuest} flags per quest and {_budget.Max} per player");
        }
    }

    /// <summary>Like <see cref="SetFlag"/>, but returns false instead of throwing when a limit would be passed</summary>
    public bool TrySetFlag(string flag, int value)
    {
        if (!IsValidName(flag))
        {
            throw new ArgumentException($"Not a valid flag name: '{flag}'", nameof(flag));
        }

        var had = _flags.TryGetValue(flag, out var old);
        if (value == 0)
        {
            if (!had) return true;
            _flags.Remove(flag);
            _budget.Used--;
            Tell();
            return true;
        }

        if (had && old == value) return true;
        if (!had && (_flags.Count >= MaxFlagsPerQuest || _budget.Used >= _budget.Max))
        {
            return false;
        }

        if (!had) _budget.Used++;
        _flags[flag] = value;
        Tell();
        return true;
    }

    /// <summary>Adds to a flag (a counter) and returns the new value, which stops at the limits of an int</summary>
    public int AddFlag(string flag, int delta)
    {
        var value = (int)Math.Clamp((long)GetFlag(flag) + delta, int.MinValue, int.MaxValue);
        SetFlag(flag, value);
        return value;
    }

    public bool ClearFlag(string flag)
    {
        var had = HasFlag(flag);
        if (had) SetFlag(flag, 0);
        return had;
    }

    /// <summary>Back to the start: no state, no flags</summary>
    public void Reset()
    {
        if (IsEmpty) return;
        _budget.Used -= _flags.Count;
        _flags.Clear();
        Name = "";
        Tell();
    }

    /// <summary>
    /// Puts what the database holds into a state that has none, without raising <see cref="Changed"/>. What is not
    /// valid or does not fit the limits is left out (a row edited by hand, a limit lowered since): returns how many
    /// were left out.
    /// </summary>
    public int Load(string name, IEnumerable<KeyValuePair<string, int>> flags)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(flags);
        var left = 0;
        Name = name.Length == 0 || IsValidName(name) ? name : "";
        if (Name != name) left++;
        foreach (var (flag, value) in flags)
        {
            if (value == 0 || !IsValidName(flag) || _flags.Count >= MaxFlagsPerQuest || _budget.Used >= _budget.Max ||
                _flags.ContainsKey(flag))
            {
                left++;
                continue;
            }

            _flags[flag] = value;
            _budget.Used++;
        }

        return left;
    }

    /// <summary>A copy of what is to be saved</summary>
    public QuestStateData ToData(IReadOnlyList<string>? replaces = null) =>
        new(QuestId, Name, [.. _flags], replaces); // one copy of at most 64 pairs per change; the order is the dictionary's
}

/// <summary>A quest passed a limit of <see cref="QuestState"/> (too many flags): a bug of the quest</summary>
public sealed class QuestLimitException(string message) : InvalidOperationException(message);
