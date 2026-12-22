using System.Collections.Immutable;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Drops;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Services;

/// <summary>A line of the file has a section per monster rank, pawn to super knight: <paramref name="Rank"/> is its index</summary>
public record struct CommonDropEntry(byte MinLevel, byte MaxLevel, uint ItemProtoId, float Chance, byte Rank = 0);

public record struct EtcItemDropEntry(uint ItemProtoId, float Multiplier);

/// <summary>A pile of monster gold (item 1 with <paramref name="Amount"/>), placed this far from the monster</summary>
public record struct GoldDrop(ItemInstance Item, uint Amount, int OffsetX, int OffsetY);

public interface IDropProvider
{
    MonsterItemGroup? GetMonsterDropsForMob(uint monsterProtoId);
    DropItemGroup? GetDropItemsGroupForMob(uint monsterProtoId);

    ImmutableArray<EtcItemDropEntry> EtcDrops { get; }

    ImmutableArray<CommonDropEntry> CommonDrops { get; }

    ImmutableArray<LevelItemGroup> LevelDrops { get; }
    (int deltaPercentage, int dropRange, int yangDelta) CalculateDropPercentages(IPlayerEntity player, MonsterEntity monster);

    ImmutableArray<ItemInstance> CalculateCommonDropItems(IPlayerEntity player, MonsterEntity monster, int delta,
        int yangDelta, int range);

    ImmutableArray<ItemInstance> CalculateDropItemGroupItems(MonsterEntity monster, int delta, int yangDelta, int range);

    ImmutableArray<ItemInstance>
        CalculateMobDropItemGroupItems(IPlayerEntity player, MonsterEntity monster, int delta, int range);

    ImmutableArray<ItemInstance> CalculateLevelDropItems(IPlayerEntity player, MonsterEntity monster, int delta,
        int range);

    ImmutableArray<ItemInstance> CalculateEtcDropItems(MonsterEntity monster, int delta, int yangDelta, int range);
    ImmutableArray<ItemInstance> CalculateMetinDropItems(MonsterEntity monsterEntity, int delta, int range);

    /// <summary>The gold a kill drops (the original's gold reward): none, or one or more piles</summary>
    ImmutableArray<GoldDrop> CalculateGoldDrops(IPlayerEntity player, MonsterEntity monster);

    /// <summary>The amount of a drop of item number 1 (yang) of an item table, after the server's yang rate (<c>Game:Rates:GoldAmount</c>)</summary>
    uint TableYangAmount(uint amount);
}