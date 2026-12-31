namespace Pallasite.API.Game.Types.Entities;

public enum AnimationType
{
    RUN,
    WALK,

    /// <summary>
    /// A monster's normal attack: the mean length of its attack motions, weighted as its motion list weighs them
    /// (the client picks one by those weights); no accumulation
    /// </summary>
    ATTACK
}
