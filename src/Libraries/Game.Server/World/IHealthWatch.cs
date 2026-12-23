namespace Pallasite.Game.World;

/// <summary>
/// Whoever wants to know when a monster is hurt and still alive (a boss that calls help below half its life, a quest, an event). Null on every monster
/// that nobody watches, so the hit costs one check. Called on the tick, after the damage, never for the hit that kills.
/// </summary>
internal interface IHealthWatch
{
    void Hurt(Entities.MonsterEntity monster);
}
