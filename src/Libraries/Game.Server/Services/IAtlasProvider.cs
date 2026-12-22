using Pallasite.API.Game.World;

namespace Pallasite.Game.Services;

public interface IAtlasProvider
{
    Task<IEnumerable<IMap>> GetAsync(IWorld world);
}