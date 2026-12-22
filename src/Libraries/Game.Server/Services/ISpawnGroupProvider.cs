using Pallasite.API.Game.World;

namespace Pallasite.Game.Services;

public interface ISpawnGroupProvider
{
    Task<IEnumerable<SpawnGroup>> GetSpawnGroupsAsync();
    Task<IEnumerable<SpawnGroupCollection>> GetSpawnGroupCollectionsAsync();
}