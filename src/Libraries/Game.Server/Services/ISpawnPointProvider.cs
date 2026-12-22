using Pallasite.Game.World;

namespace Pallasite.Game.Services;

public interface ISpawnPointProvider
{
    Task<SpawnPoint[]> GetSpawnPointsForMapAsync(string name);
}