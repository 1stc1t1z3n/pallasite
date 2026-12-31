using Pallasite.API.Game.World;

namespace Pallasite.API.Features;

// The three kinds of event. The answers do not depend on the order of the listeners, so there are no priorities. All run
// on the tick and return at once: no awaiting, no I/O, no lock. Slow work is started here and awaited elsewhere.

/// <summary>Hears that something happened. It is too late to change it. One that throws is logged; the others still hear it.
/// One that throws ten times in a minute is left out of that event until the restart, in all three kinds</summary>
public interface IOn<T> where T : struct
{
    void On(in T e);
}

/// <summary>Is asked before something happens. One refusal is enough, and one that throws refuses (until it is
/// left out: what must never be allowed is refused by the core, not by a feature)</summary>
public interface IAsk<T> where T : struct
{
    /// <returns>null to allow it, or what the player reads instead (<see cref="Text.None"/> refuses and says nothing)</returns>
    Text? Ask(in T e);
}

/// <summary>Raises or lowers a number of the game. The percentages of all listeners are added, then the core limits the sum</summary>
public interface IModify<T> where T : struct
{
    /// <returns>50 is half more, -50 half less, 0 nothing. One that throws counts as 0</returns>
    int Percent(in T e);
}

/// <summary>Fact: the player is on the map, after a login or a warp to this server</summary>
public readonly record struct PlayerEntered(IPlayerEntity Player);

/// <summary>
/// Fact: the player left this server (logout, lost connection, kick, warp to another); its save has ended, well or badly.
/// Once for each time it entered, however many ways out ran together. The entity is gone, so this only says who it was.
/// <see cref="IWorld.DespawnEntity"/> on a player saves nothing and raises nothing: use <see cref="IWorld.DespawnPlayerAsync"/>
/// </summary>
public readonly record struct PlayerLeft(uint PlayerId, string Name);

/// <summary>
/// Fact: the player's client asked for our notices (the ask of the quest panel, once after a login or a warp): from now on
/// <see cref="Pallasite.Game.PlayerExtensions.SendNotice"/> reaches it. A feature sends the state of what it owns here (the arena's, the
/// dungeon's...), so that the client has it after entering
/// </summary>
public readonly record struct PlayerAskedNotices(IPlayerEntity Player);

/// <summary>
/// Fact: a player's hit killed a monster or a metin stone, after the drops and the experience. <paramref name="Killer"/>
/// gave the last hit; the experience and the drops may be of others, by the damage they did
/// </summary>
public readonly record struct MonsterKilled(IPlayerEntity Killer, IEntity Monster);

/// <summary>
/// Fact: the player has a new level; several levels at once are one event. It may come in the middle of a kill, while
/// the experience is being shared: a listener does not hit nor kill anything
/// </summary>
public readonly record struct LevelUp(IPlayerEntity Player, byte Level);

/// <summary>Question: <paramref name="Player"/> opens a trade with <paramref name="Other"/>; the core has allowed it</summary>
public readonly record struct TradeStart(IPlayerEntity Player, IPlayerEntity Other);

/// <summary>
/// Number: the experience of a kill for <paramref name="Player"/>, asked for each one who shares it. It comes after the
/// rate of the server and before the limit of a kill (a tenth of the level), which a feature does not pass
/// </summary>
public readonly record struct ExperienceGain(IPlayerEntity Player, IEntity Monster);

/// <summary>Number: the chance of every item drop of a kill (not the gold); <paramref name="Player"/> is who the drops belong to</summary>
public readonly record struct ItemDropChance(IPlayerEntity Player, IEntity Monster);
