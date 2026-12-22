using System.Runtime.CompilerServices;

namespace Pallasite.Game;

/// <summary>
/// The damage each attacker did to one monster (BAL-05, second half): a fixed table of <see cref="Slots"/> attackers in the
/// monster itself, so a hit allocates nothing (rule 5). An attacker is a player; whatever it uses (a mount, a poison, a fire)
/// is counted for the player. The total counts every point of damage dealt, also what the table could not keep, so the shares
/// worked out from it never add up to more than the whole.
/// </summary>
internal struct DamageTable
{
    public const int Slots = 8;

    public struct Entry
    {
        public uint PlayerId;
        public int Damage;
    }

    [InlineArray(Slots)]
    private struct Buffer
    {
        private Entry _first;
    }

    private Buffer _entries;

    public int Count { get; private set; }

    /// <summary>All the damage dealt to the monster by players, in points actually taken from its health</summary>
    public long Total { get; private set; }

    public readonly Entry this[int index] => _entries[index];

    /// <summary>
    /// A hit of <paramref name="dealt"/> points. When the table is full, a new attacker takes the place of the one that
    /// did the least if it did more than it with this hit; otherwise its damage is only in the total.
    /// </summary>
    // ponytail: more than 8 attackers at once on one monster: the smallest give way. Raise Slots if it ever matters.
    public void Add(uint playerId, int dealt)
    {
        if (dealt <= 0) return;
        Total += dealt;
        for (var i = 0; i < Count; i++)
        {
            if (_entries[i].PlayerId != playerId) continue;
            _entries[i].Damage += dealt;
            return;
        }

        if (Count < Slots)
        {
            _entries[Count++] = new Entry { PlayerId = playerId, Damage = dealt };
            return;
        }

        var least = 0;
        for (var i = 1; i < Count; i++)
        {
            if (_entries[i].Damage < _entries[least].Damage) least = i;
        }

        if (_entries[least].Damage < dealt) _entries[least] = new Entry { PlayerId = playerId, Damage = dealt };
    }
}

/// <summary>The grouping and the shares of a monster's attackers: pure, over spans</summary>
internal static class DamageSplit
{
    /// <summary>
    /// Groups the attackers that can still be rewarded: a party counts as one attacker (the entries with the same
    /// <paramref name="party"/> object), the others alone. For each entry <paramref name="leader"/> is the first entry of its
    /// group (-1: not rewarded) and <paramref name="groupDamage"/> at a leader is the sum of its group. Returns the index of the
    /// owner of the drops: the member who did the most damage in the group that did the most (the first one on a tie), or -1.
    /// </summary>
    public static int Group(ReadOnlySpan<int> damage, ReadOnlySpan<object?> party, ReadOnlySpan<bool> eligible,
        Span<int> leader, Span<long> groupDamage)
    {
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
        }

        var top = -1;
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

    /// <summary>The part of the monster's experience for a group that did <paramref name="part"/> of <paramref name="total"/>, cut down</summary>
    public static int Experience(int monsterExperience, long part, long total) =>
        total <= 0 ? 0 : (int)Math.Min(monsterExperience, monsterExperience * part / total);
}
