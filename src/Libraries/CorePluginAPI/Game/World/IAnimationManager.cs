using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;

namespace Pallasite.API;

public interface IAnimationManager
{
    /// <summary>
    /// Get animation for specific entity type id
    /// </summary>
    /// <param name="id">Player Class or Monster ID</param>
    /// <param name="type">The main animation type</param>
    /// <param name="subType">The sub animation type</param>
    /// <returns>The animation or null if the animation doesn't exists</returns>
    Animation? GetAnimation(uint id, AnimationType type, AnimationSubType subType);

    /// <summary>
    /// Seconds into the special motion of a monster's skill slot (0 to 4) at which its area blow lands, from its motion file; null when the
    /// monster has no such motion or the file has no blow. An implementation that does not read them has none.
    /// </summary>
    TimeSpan? GetSpecialBlow(uint monsterId, int slot) => null;
}
