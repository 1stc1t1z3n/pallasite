using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Pallasite.Game;

/// <summary>
/// The damage each attacker did to one monster (BAL-05, second half). A line is one player together with the party he was in
/// when he hit (0: none), so a party formed or joined during the fight does not change what was done before. The first
/// <see cref="Inline"/> lines are in the monster itself; a monster with more attackers (a stone, a boss) takes a bigger table from
/// the shared pool once, so a hit allocates nothing (rule 5). Damage is in <c>long</c>.
/// </summary>
internal struct DamageTable
{
    public const int Inline = 8;
    public const int Pooled = 64;
    public const int MaxLines = Inline + Pooled;

    public struct Entry
    {
        public uint PlayerId;
        public long PartyId;
        public long Damage;
    }

    [InlineArray(Inline)]
    private struct Buffer
    {
        private Entry _first;
    }

    private Buffer _inline;
    private Entry[]? _more;
    private int _last; // the line of the latest hit, plus one (0: none): the killer's, when the monster dies: never pushed out

    public int Count { get; private set; }

    /// <summary>All the damage players dealt: the lines and the <see cref="Remainder"/></summary>
    public long Total { get; private set; }

    /// <summary>
    /// The damage of attackers that have no line (the table was full and they did less than the smallest) and of the lines
    /// they pushed out. Nobody can be rewarded for it.
    /// </summary>
    public long Remainder { get; private set; }

    public readonly Entry this[int index] => index < Inline ? _inline[index] : _more![index - Inline];

    [UnscopedRef]
    private ref Entry At(int index)
    {
        if (index < Inline) return ref _inline[index];
        return ref _more![index - Inline];
    }

    /// <summary>
    /// A hit of <paramref name="dealt"/> points by a player who is in party <paramref name="partyId"/> (0: none). When the
    /// table is full, a new attacker takes the place of the smallest line (never the latest attacker's) if his hit is more than
    /// it has accumulated, or at once when <paramref name="lethal"/> (the killer always has a line); otherwise it goes to the
    /// <see cref="Remainder"/>.
    /// </summary>
    public void Add(uint playerId, long partyId, long dealt, bool lethal = false)
    {
        if (dealt <= 0) return;
        Total += dealt;
        for (var i = 0; i < Count; i++)
        {
            ref var line = ref At(i);
            if (line.PlayerId != playerId || line.PartyId != partyId) continue;
            line.Damage += dealt;
            _last = i + 1;
            return;
        }

        if (Count == Inline && _more is null) _more = ArrayPool<Entry>.Shared.Rent(Pooled);
        if (Count < MaxLines)
        {
            At(Count) = new Entry { PlayerId = playerId, PartyId = partyId, Damage = dealt };
            _last = ++Count;
            return;
        }

        var least = -1;
        for (var i = 0; i < Count; i++)
        {
            if (i + 1 != _last && (least < 0 || At(i).Damage < At(least).Damage)) least = i;
        }

        if (lethal || At(least).Damage < dealt)
        {
            Remainder += At(least).Damage;
            At(least) = new Entry { PlayerId = playerId, PartyId = partyId, Damage = dealt };
            _last = least + 1;
        }
        else
        {
            Remainder += dealt;
        }
    }

    /// <summary>Gives the bigger table back to the pool; the lines in it are gone</summary>
    public void Release()
    {
        if (_more is null) return;
        ArrayPool<Entry>.Shared.Return(_more);
        _more = null;
        Count = Math.Min(Count, Inline);
    }

    /// <summary>Forgets every line, the inline ones and the totals too: nobody hurt it</summary>
    public void Clear()
    {
        Release();
        this = default;
    }
}

/// <summary>The grouping and the shares of a monster's attackers: pure, over spans</summary>
internal static class DamageSplit
{
    /// <summary>
    /// Groups the lines that can be rewarded: the lines with the same <paramref name="party"/> object are one attacker, the
    /// others alone. For each line <paramref name="leader"/> is the first line of its group (-1: not rewarded) and
    /// <paramref name="groupDamage"/> at a leader is the group's sum. <paramref name="rewarded"/> is the damage of all the
    /// rewarded lines: the experience is split between those only, so that somebody who cannot be rewarded (dead, gone, too far)
    /// takes nothing from the others and gives them nothing they could not have had alone. Returns the line of the owner of the
    /// drops: the line with the most damage in the group with the most (the first on a tie), or -1.
    /// </summary>
    public static int Group(ReadOnlySpan<long> damage, ReadOnlySpan<object?> party, ReadOnlySpan<bool> eligible,
        Span<int> leader, Span<long> groupDamage, out long rewarded) =>
        Group(damage, party, eligible, leader, groupDamage, out rewarded, out _);

    /// <summary>
    /// As above; <paramref name="top"/> is the group with the largest sum of damage (a party counts as one, all its members' damage
    /// added), as the line of its leader: the one that gets the 20 % of the experience (<see cref="Experience(int,long,long,bool)"/>).
    /// The first on a tie, -1 when nobody can be rewarded.
    /// </summary>
    public static int Group(ReadOnlySpan<long> damage, ReadOnlySpan<object?> party, ReadOnlySpan<bool> eligible,
        Span<int> leader, Span<long> groupDamage, out long rewarded, out int top)
    {
        rewarded = 0;
        for (var i = 0; i < damage.Length; i++)
        {
            leader[i] = -1;
            groupDamage[i] = 0;
        }

        for (var i = 0; i < damage.Length; i++)
        {
            if (!eligible[i]) continue;
            leader[i] = i;
            for (var j = 0; party[i] is not null && j < i; j++)
            {
                if (eligible[j] && ReferenceEquals(party[j], party[i])) { leader[i] = leader[j]; break; }
            }

            groupDamage[leader[i]] += damage[i];
            rewarded += damage[i];
        }

        top = -1;
        for (var i = 0; i < damage.Length; i++)
        {
            if (leader[i] == i && (top < 0 || groupDamage[i] > groupDamage[top])) top = i;
        }

        var owner = -1;
        for (var i = 0; top >= 0 && i < damage.Length; i++)
        {
            if (leader[i] == top && (owner < 0 || damage[i] > damage[owner])) owner = i;
        }

        return owner;
    }

    /// <summary>
    /// The biggest damager of the monster: ONE character, never a party's sum. A character may have several lines (he hit in
    /// different parties), which are added. Only <paramref name="eligible"/> lines count; the first found stays on a tie. Returns the
    /// first line of the character, or -1.
    /// </summary>
    public static int Biggest(ReadOnlySpan<uint> player, ReadOnlySpan<long> damage, ReadOnlySpan<bool> eligible)
    {
        var best = -1;
        var bestSum = 0L;
        for (var i = 0; i < damage.Length; i++)
        {
            if (!eligible[i] || FirstOf(player, eligible, i) != i) continue;
            var sum = SumOf(player, damage, eligible, i);
            if (best < 0 || sum > bestSum) (best, bestSum) = (i, sum);
        }

        return best;
    }

    /// <summary>
    /// The characters in line for the items when two or more fall: those who did at least a tenth of <paramref name="total"/> (all the
    /// damage, what nobody can be rewarded for too), highest first (the first to hit first on a tie). Fills <paramref name="order"/> with the
    /// first line of each and returns how many; none: nobody owns the items.
    /// </summary>
    public static int TurnOrder(ReadOnlySpan<uint> player, ReadOnlySpan<long> damage, ReadOnlySpan<bool> eligible, long total, Span<int> order)
    {
        var count = 0;
        Span<long> sums = stackalloc long[damage.Length]; // each character's sum, once
        for (var i = 0; i < damage.Length; i++)
        {
            if (!eligible[i] || FirstOf(player, eligible, i) != i) continue;
            var sum = sums[i] = SumOf(player, damage, eligible, i);
            if (sum * 10 < total) continue;
            // an insertion by the sum, behind those with as much: the table is 72 lines at most
            var at = count++;
            while (at > 0 && sums[order[at - 1]] < sum)
            {
                order[at] = order[at - 1];
                at--;
            }

            order[at] = i;
        }

        return count;
    }

    private static int FirstOf(ReadOnlySpan<uint> player, ReadOnlySpan<bool> eligible, int line)
    {
        for (var j = 0; j < line; j++)
        {
            if (eligible[j] && player[j] == player[line]) return j;
        }

        return line;
    }

    private static long SumOf(ReadOnlySpan<uint> player, ReadOnlySpan<long> damage, ReadOnlySpan<bool> eligible, int line)
    {
        long sum = 0;
        for (var j = line; j < damage.Length; j++)
        {
            if (eligible[j] && player[j] == player[line]) sum += damage[j];
        }

        return sum;
    }

    /// <summary>The part of the monster's experience for a group that did <paramref name="part"/> of <paramref name="rewarded"/>, cut down and kept in range</summary>
    public static int Experience(int monsterExperience, long part, long rewarded) =>
        Experience(monsterExperience, part, rewarded, isTop: false);

    /// <summary>
    /// The classic rule (docs/design/combat/damage-split.md): the group with the most damage first takes a fifth of the experience, cut
    /// down, and its share of the other four fifths like the rest. Alone, the 20 % and the 80 % are the whole.
    /// </summary>
    public static int Experience(int monsterExperience, long part, long rewarded, bool isTop)
    {
        if (rewarded <= 0 || monsterExperience <= 0 || part <= 0) return 0;
        var first = monsterExperience / 5;
        var share = (decimal)(monsterExperience - first) * part / rewarded; // decimal: the product of two longs would not fit a long
        return (int)Math.Clamp(Math.Floor(share) + (isTop ? first : 0), 0, monsterExperience);
    }
}
