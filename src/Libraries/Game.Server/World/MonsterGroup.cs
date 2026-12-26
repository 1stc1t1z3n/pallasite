using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.World;

public class MonsterGroup
{
#pragma warning disable CA1002 // no lists - is okay because we wanna pool this object
    public List<MonsterEntity> Monsters { get; } = [];
#pragma warning restore CA1002
    public SpawnPoint? SpawnPoint { get; set; }

    /// <summary>Some monster of it counts for the share of the map that stands (<see cref="Map.EnqueueGroupRespawn"/>): not a metin, a boss or an NPC</summary>
    internal bool Counted { get; set; }

    /// <summary>
    /// How many monsters of it the map counts as standing. A group counts whole, as many as it came with, until its last member dies (it comes
    /// back only then), and all of them leave the count together
    /// </summary>
    internal int CountedMembers { get; set; }

    /// <summary>The leader it came with (a single monster is its own): the classic respawn counts the group as missing once this one is gone</summary>
    internal MonsterEntity? Leader { get; set; }

    /// <summary>The body of <see cref="Leader"/> was removed</summary>
    internal bool LeaderGone { get; set; }

    /// <summary>A monster of it could not enter the map: its next respawn waits a while, whatever the spawn point says</summary>
    internal bool EntryFailed { get; set; }

    /// <summary>Members of its group that found no ground, tried again later (null: none). Allocated only when one is missing</summary>
    internal List<uint>? MissingMembers { get; set; }

    /// <summary>The event that tries the missing members again, 0 when none is pending</summary>
    internal long MembersEventId { get; set; }

    /// <summary>One of it was hit: the others get a share of the weight (the leader is the first to join)</summary>
    public void TriggerAll(IEntity attacker, MonsterEntity except, EDamageType damageType, uint damage)
    {
        var leaderHit = Monsters.Count > 0 && ReferenceEquals(Monsters[0], except);
        foreach (var monster in Monsters)
        {
            if (!ReferenceEquals(monster, except)) monster.Trigger(attacker, damageType, damage, leaderHit);
        }
    }
}