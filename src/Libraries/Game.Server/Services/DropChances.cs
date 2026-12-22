using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.Drops;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Services;

/// <summary>
/// The chance of a drop at a player's level, in one place: the kill (<see cref="DropProvider"/>), the wiki export and the party finder
/// all read it here. It draws nothing and leaves out the player's own bonuses, premium, events and the lucky kills.
/// </summary>
/// <param name="Monster">Null: any monster of <paramref name="Rank"/></param>
/// <param name="Chance">In % for each kill, with the server's rate of the items in it</param>
/// <param name="Rule"><c>each</c> is drawn on its own, <c>oneOf</c> is one item of a list, <c>fromLevel</c> does not change with the levels (it needs the player at <paramref name="MinLevel"/>)</param>
internal sealed record DropRow(uint? Monster, EMonsterLevel? Rank, uint Item, uint Count, double Chance, string Rule, uint MinLevel = 0, uint MaxLevel = 0);

internal static class DropChances
{
    /// <summary>The table of bosses is for a boss that is no stone, whatever a metin's rank</summary>
    internal static bool IsBoss(EEntityType type, EMonsterLevel rank) => type != EEntityType.STONE && rank >= EMonsterLevel.BOSS;

    /// <summary>The percentage by level difference: the table entry for <c>monster level + 15 - player level</c>, clamped to the table</summary>
    internal static uint LevelPercent(DeltaChances delta, uint playerLevel, uint monsterLevel, bool boss)
    {
        var table = boss ? delta.BossOrOriginal : delta.NormalOrOriginal;
        return table[Math.Clamp((int)monsterLevel + 15 - (int)playerLevel, 0, table.Count - 1)];
    }

    /// <summary>The metin stone of a monster, by halves like the kill: the list is in the order of the monsters' numbers</summary>
    internal static MetinStoneDrop? Metin(IReadOnlyList<MetinStoneDrop> stones, uint monster)
    {
        var index = 0;
        var upper = stones.Count - 1;
        while (index < upper)
        {
            var middle = index + (upper - index) / 2;
            if (stones[middle].MonsterProtoId.CompareTo((int)monster) < 0) index = middle + 1;
            else upper = middle;
        }

        return index < stones.Count && stones[index].MonsterProtoId == monster ? stones[index] : null;
    }

    /// <summary>What a monster drops for a player of this level, as the kill draws it (the rows of a level group are those of any level: see MinLevel)</summary>
    internal static IEnumerable<DropRow> Rows(IDropProvider drops, GameOptions options, MonsterData monster, uint playerLevel)
    {
        var (delta, yangDelta) = Deltas(options, LevelPercent(options.Drops.Delta, playerLevel, monster.Level, IsBoss(monster.Type, (EMonsterLevel)monster.Rank)));
        foreach (var drop in drops.GetDropItemsGroupForMob(monster.Id)?.Drops ?? [])
            yield return new(monster.Id, null, drop.ItemProtoId, Amount(drops, drop.ItemProtoId, drop.Amount),
                Percent(DropProvider.TableChance(drop.Chance, DropProvider.TableDelta(drop.ItemProtoId, delta, yangDelta))), "each");
        foreach (var drop in drops.EtcDrops.Where(d => d.ItemProtoId == monster.DropItemId))
            yield return new(monster.Id, null, drop.ItemProtoId, Amount(drops, drop.ItemProtoId, 1),
                Percent(DropProvider.TableChance(drop.Multiplier, DropProvider.TableDelta(drop.ItemProtoId, delta, yangDelta))), "each");
        if (drops.GetMonsterDropsForMob(monster.Id) is { IsEmpty: false } group)
        {
            for (var i = 0; i < group.Drops.Length; i++)
            {
                yield return new(monster.Id, null, group.Drops[i].ItemProtoId, Amount(drops, group.Drops[i].ItemProtoId, group.Drops[i].Amount),
                    Round(Percent(DropProvider.KillGroupChance(group.MinKillCount, delta)) * group.ShareOf(i)), "oneOf");
            }
        }

        foreach (var group2 in drops.LevelDrops.Where(d => d.MonsterProtoId == monster.Id))
        foreach (var drop in group2.Drops)
            yield return new(monster.Id, null, drop.ItemProtoId, Amount(drops, drop.ItemProtoId, drop.Amount), Percent(drop.Chance, DropProvider.LevelDropRange), "fromLevel", group2.LevelLimit);

        // the spirit stones of a metin: one of the list, and then its grade
        var stones = options.Drops;
        if (monster.Type != EEntityType.STONE || Metin(stones.MetinStones, monster.Id) is not { } metin) yield break;
        var grades = Enumerable.Range(0, DropProvider.StoneGradeRolls).GroupBy(roll => DropProvider.StoneGrade(metin.RankChance, roll))
            .Select(g => (Grade: g.Key, Part: g.Count() / (double)DropProvider.StoneGradeRolls)).OrderBy(g => g.Grade).ToList();
        foreach (var stone in stones.SpiritStones)
        foreach (var (grade, part) in grades)
            yield return new(monster.Id, null, stone + (uint)grade * DropProvider.StoneGradeStep, 1,
                Round(Percent(DropProvider.MetinChance(metin.DropChance, delta)) * part / stones.SpiritStones.Count), "oneOf");
    }

    /// <summary>The drops of any monster of a rank, at the level of the monster: they do not depend on the player's level, and no monster is named</summary>
    internal static IEnumerable<DropRow> Common(IDropProvider drops, GameOptions options) => drops.CommonDrops.Select(d =>
    {
        var (delta, yangDelta) = Deltas(options, LevelPercent(options.Drops.Delta, 0, 0, IsBoss(EEntityType.MONSTER, (EMonsterLevel)d.Rank)));
        return new DropRow(null, (EMonsterLevel)d.Rank, d.ItemProtoId, Amount(drops, d.ItemProtoId, 1),
            Percent(DropProvider.TableChance(d.Chance, DropProvider.TableDelta(d.ItemProtoId, delta, yangDelta))), "common", d.MinLevel, d.MaxLevel);
    });

    /// <summary>The delta of the kill with the server's rate of the items, and the same without it (for yang)</summary>
    private static (int Delta, int YangDelta) Deltas(GameOptions options, uint percent) =>
        (DropProvider.Delta(percent, options.Rates.Item), DropProvider.Delta(percent, 100));

    /// <summary>What a drop gives: the count of an item, and for yang (item number 1) the amount after the server's yang rate</summary>
    private static uint Amount(IDropProvider drops, uint item, uint count) => item == 1 ? drops.TableYangAmount(count) : count;

    private static double Percent(double chance, int range = DropProvider.DropRange) => Round(Math.Min(100, chance / range * 100));

    // a chance is a float in the server: past this it is only noise
    private static double Round(double percent) => Math.Round(percent, 6);
}
