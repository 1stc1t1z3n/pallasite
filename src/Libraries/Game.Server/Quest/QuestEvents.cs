using Pallasite.API.Game.World;

namespace Pallasite.Game.Quest;

/// <summary>What happened to a player that a quest can listen to (QM-04). Each is a bit of <see cref="PlayerEntity.QuestListens"/></summary>
public enum QuestEventKind
{
    /// <summary>A monster died by the player's hand or by a party member's on the same map and near it. <see cref="QuestEventArgs.Id"/>: the monster's number</summary>
    Kill,

    /// <summary>The player came into the world: a login, or the arrival after a warp to another map</summary>
    Login,

    /// <summary>The player left the world: a logout, or the leaving for a warp. Its callback runs before the save: no waiting in it</summary>
    Logout,

    /// <summary>A level was gained. <see cref="QuestEventArgs.Id"/>: the new level</summary>
    LevelUp,

    /// <summary>Items were used up. <see cref="QuestEventArgs.Id"/>: the item's number, <see cref="QuestEventArgs.Count"/>: how many</summary>
    Use,

    /// <summary>An item was put on. <see cref="QuestEventArgs.Id"/>: the item's number</summary>
    Equip,

    /// <summary>An item was bought at a shop, after it was paid and stored. <see cref="QuestEventArgs.Id"/>: the item's number, <see cref="QuestEventArgs.Count"/>: how many</summary>
    ShopBuy,

    /// <summary>A skill went up a level. <see cref="QuestEventArgs.Id"/>: the skill's number, <see cref="QuestEventArgs.Count"/>: its new level</summary>
    SkillUp,

    /// <summary>A fight of a duel ended in a death. <see cref="QuestEventArgs.Won"/> and <see cref="QuestEventArgs.Other"/>: the other fighter</summary>
    DuelEnd,

    /// <summary>The player joined a party, or made one</summary>
    PartyJoin,

    /// <summary>The player's validated movement came into a place a quest asked for (<see cref="Quest.RegisterArrival"/>). <see cref="QuestEventArgs.Id"/>: the place's number</summary>
    Arrive,

    /// <summary>The player's skill path was set (the window, the dialog or a command). <see cref="QuestEventArgs.Id"/>: the group</summary>
    SkillGroup,

    /// <summary>The player got on a horse (his own or a hired one)</summary>
    Mount,

    /// <summary>The player got off a horse, whatever the way: the key, a click, death, no stamina, a warp, a logout. Its callback runs on the tick: no waiting in it</summary>
    Dismount,

    /// <summary>The server put the player somewhere (a call, a staff move): not a step of his own. Its callback runs on the tick</summary>
    Placed,
}

/// <summary>What a quest event carries; a struct, so raising an event allocates nothing</summary>
/// <param name="Kind">which event</param>
/// <param name="Id">the number of the monster, item, skill or level: see <see cref="QuestEventKind"/></param>
/// <param name="Count">how many, or the new level of a skill</param>
/// <param name="Other">the other player of a duel</param>
/// <param name="Won">for a duel: this player won</param>
/// <param name="Victim">for a kill: the monster that died (where it stood counts for who was near it)</param>
/// <param name="Own">for a kill: he is the one player who did most of the damage, whoever struck last: the owner of the drops (<see cref="World.Entities.MonsterEntity.DropOwner"/>)</param>
/// <param name="OnlyOwn">for a kill, with <paramref name="Own"/>: neither he nor his party struck last, so only a goal that says <c>alone</c> counts it. No other quest is told</param>
/// <param name="Called">for a kill: a stone, a boss or a wave called the monster, or it gives no loot. A condition refuses these before it counts anything for a reward</param>
public readonly record struct QuestEventArgs(QuestEventKind Kind, uint Id = 0, uint Count = 0, IPlayerEntity? Other = null, bool Won = false, bool Called = false, IEntity? Victim = null, bool Own = true, bool OnlyOwn = false);

/// <summary>What a step of a quest asks for: the kinds are those of <see cref="Pallasite.API.Packets.Quest.QuestSteps"/> (the panel shows an icon for each)</summary>
public enum QuestStepKind : byte
{
    None = 0,
    Monster = 1,
    Item = 2,
    Person = 3,
    Duel = 4,
    Place = 5,
}

/// <summary>One thing a quest asks for in its step (QM-12): <paramref name="Key"/> is the quest's text (it ends in <c>.step</c>), <paramref name="Done"/> of <paramref name="Total"/> (1: no numbers)</summary>
public readonly record struct QuestStep(QuestStepKind Kind, string Key, int Done, int Total, object? Arg = null);

/// <summary>One thing a quest does for an event of its player: the callback runs when the condition (if any) holds</summary>
internal sealed record QuestEventHandler(QuestEventKind Kind, Func<QuestEventArgs, Task> Callback, Func<QuestEventArgs, bool>? Condition);

/// <summary>QM-07: a round place on a map that a quest waits for the player to come into. <see cref="Inside"/> makes it fire once for each entering</summary>
internal sealed class QuestArea(uint id, string map, int x, int y, int radius, Func<bool>? when)
{
    /// <summary>Only while this holds is the place asked for (the quest's step); null: always</summary>
    public Func<bool>? When { get; } = when;
    public uint Id { get; } = id;
    public string Map { get; } = map;
    public int X { get; } = x;
    public int Y { get; } = y;
    public long RadiusSquared { get; } = (long)radius * radius;
    public bool Inside { get; set; }

    /// <summary>A push into the circle counts as being inside it, so only a step of his own that comes in from outside arrives (a ride's places)</summary>
    public bool NotByPush { get; init; }
}

/// <summary>QM-05: an item that a monster drops only for a player whose quest asks for it (<see cref="Quest.RegisterDrop"/>)</summary>
/// <param name="Tradeable">The writer says that it is not bound to its owner</param>
internal sealed record QuestDrop(uint Monster, uint Item, double Percent, int Max, Func<bool>? Condition, bool Tradeable = false);
