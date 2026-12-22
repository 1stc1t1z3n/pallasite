using System.Collections.Immutable;
using Pallasite.API.Game.World;
using Pallasite.Core.Utils;

namespace Pallasite.Game.Extensions;

public static class GameExtensions
{
    extension(IEntity entity)
    {
        public ImmutableArray<IPlayerEntity> NearbyPlayers => [.. entity.NearbyEntities.OfType<IPlayerEntity>()];

        public double DistanceTo(IEntity e2)
        {
            ArgumentNullException.ThrowIfNull(e2);
            return MathUtils.Distance(entity.PositionX, entity.PositionY, e2.PositionX, e2.PositionY);
        }
    }
}