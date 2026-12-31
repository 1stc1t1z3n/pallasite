using Pallasite.Game.Extensions;

namespace Pallasite.Game.Skills;

/// <summary>
/// The classic bosses with skills and where each skill hits (docs/design/monsters/monster-skills.md). The moments of the hits, the distances ahead, the two slots and
/// the 50 % are classic defaults (no public source); the radius, cooldown, damage percent and push are our choice. Units are the map's (100 a metre).
/// </summary>
internal static class ClassicRows
{
    private const double First = 10, Other = 15; // cooldowns, seconds

    internal static readonly IReadOnlyDictionary<uint, MonsterSkillRow> ByMonster = Build();

    private static Dictionary<uint, MonsterSkillRow> Build()
    {
        var demonKing = Row(130, First, [Hit(0.9, 200, 250), Hit(1.0, 500, 250)]);
        MonsterSkillHit[] reaper = [Hit(0.4, 300, 250), Hit(0.65, 300, 250), Hit(1.2, 300, 250)];
        var darkLeader = Row(200, First, [Hit(0.9, 400, 300)], Row(200, Other, [Hit(0.2, 0, 300)], slot: 1));
        var rows = new Dictionary<uint, MonsterSkillRow>
        {
            [691] = Row(200, First, [Hit(0.96, 300, 300)]), // Orc Chief
            [791] = darkLeader,
            [792] = darkLeader,
            [1091] = demonKing, // Demon King
            [1092] = demonKing, // Proud Demon King
            [1093] = Row(100, First, reaper, Row(200, Other, [Hit(0.3, 0, 400)], slot: 1, push: 400)), // Death Reaper
            [1304] = Row(200, First, [Hit(0.6, 300, 300)]), // Yellow Tiger Ghost
            [1901] = Row(200, First, [Hit(1.2, 0, 400)], Row(200, Other, [Hit(0.35, 0, 400)], slot: 1)), // Nine Tails
            [2091] = Row(200, First, [Hit(0.65, 300, 300)]), // Queen Spider
            [2092] = Row(200, First, [Hit(0.96, 350, 300)]), // Spider Baroness
            [2191] = Row(130, First, [Hit(0.9, 200, 250), Hit(1.1, 200, 250)], Row(200, Other, [Hit(0.8, 500, 300)], slot: 1)), // Giant Tortoise
            [2206] = Row(200, First, [Hit(1.15, 300, 300)]), // Flame King
            [2597] = Row(100, First, reaper, Row(200, Other, [Hit(0.25, 0, 400)], slot: 1, push: 400)), // Charon
            [2598] = Row(200, First, [Hit(0.66, 50, 250), Hit(0.72, 450, 250), Hit(0.78, 800, 250)], // Azrael
                Row(130, Other, [Hit(0.5, 100, 300), Hit(1.3, 100, 600)], slot: 1)),
        };
        for (var catacomb = 2591u; catacomb <= 2596; catacomb++) rows[catacomb] = demonKing;
        return rows;
    }

    private static MonsterSkillHit Hit(double delay, int distance, int radius) => new() { DelaySeconds = delay, Distance = distance, Radius = radius };

    private static MonsterSkillRow Row(int damage, double cooldown, MonsterSkillHit[] hits, MonsterSkillRow? second = null, int slot = 0, int push = 0) =>
        new() { Slot = slot, DamagePercent = damage, CooldownSeconds = cooldown, Hits = [.. hits], Second = second, PushUnits = push };
}
