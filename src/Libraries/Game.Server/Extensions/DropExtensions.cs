using System.Collections.Immutable;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Drops;
using Pallasite.Game.Services;

namespace Pallasite.Game.Extensions;

public static class DropExtensions
{
    public static bool CanDropFor(this CommonDropEntry drop, IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return drop.MinLevel <= player.GetPoint(EPoint.LEVEL) &&
               drop.MaxLevel >= player.GetPoint(EPoint.LEVEL);
    }

    public static bool CanDropFor(this LevelItemGroup drop, IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(drop);
        ArgumentNullException.ThrowIfNull(player);
        return drop.LevelLimit <= player.GetPoint(EPoint.LEVEL);
    }

    extension(IDropProvider dropProvider)
    {
        public ImmutableArray<CommonDropEntry> GetPossibleCommonDropsForPlayer(IPlayerEntity player,
            EMonsterLevel rank)
        {
            return [.. dropProvider.CommonDrops.Where(x => x.Rank == (byte)rank && x.CanDropFor(player))];
        }

        public MonsterItemGroup? GetPossibleMobDropsForPlayer(uint monsterProtoId)
        {
            return dropProvider.GetMonsterDropsForMob(monsterProtoId);
        }

        public ImmutableArray<LevelItemGroup> GetPossibleLevelDropsForPlayer(IPlayerEntity player,
            uint monsterProtoId)
        {
            return [.. dropProvider.LevelDrops.Where(x => x.MonsterProtoId == monsterProtoId && x.CanDropFor(player))];
        }
    }
}