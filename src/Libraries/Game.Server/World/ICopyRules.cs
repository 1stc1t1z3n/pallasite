namespace Pallasite.Game.World;

/// <summary>
/// What a copy of a map asks of the world while it lives (a dungeon: its phases, its deaths, its experience). A map with none (the normal case)
/// costs one null check where it is asked. Everything is called on the tick; a death only <b>notes</b> itself, and the rules act at the end
/// of the tick.
/// </summary>
internal interface ICopyRules
{
    /// <summary>Of a hundred: what a kill on this map gives of the experience it would give</summary>
    int ExperiencePercentOf(Entities.MonsterEntity monster);

    /// <summary>Whether a character with a place may still come in at a login; false ends its place, and it logs in where it came from</summary>
    bool Admits(Entities.PlayerEntity player) => true;

    /// <summary>How long a place lasts for one who is not on the copy; null: the server's <c>Game:Dungeons:AbsentSeconds</c></summary>
    int? AbsentSeconds => null;

    /// <summary>Monsters of this vnum leave nothing on the ground here (the experience is as usual)</summary>
    bool NoDrops(Entities.MonsterEntity monster);

    /// <summary>Of a hundred: how much of the loss of experience at a death by a monster this map keeps; null says nothing, and the normal rule holds</summary>
    int? DeathLossPercent => null;

    void MonsterDied(Entities.MonsterEntity monster);

    /// <summary>The monster that stands up in the place of this one when a player kills it, 0 for none: the number of the monster table, or what the copy says</summary>
    uint RisesInto(Entities.MonsterEntity monster) => monster.Proto.ResurrectionId;

    /// <summary>Another monster stands in the place of one that is dying, told before its death: it is counted as that one was</summary>
    void Reborn(Entities.MonsterEntity dead, Entities.MonsterEntity next) { }

    /// <summary>A monster the copy was told of leaves alive: a helper whose caller died or gave up, a purge, a spawn that found no way in. Not a kill: it is only not waited for any more</summary>
    void Gone(Entities.MonsterEntity monster) { }

    /// <summary>How many phases of the copy have ended: a body that lay through the end of one is not revived</summary>
    int PhasesOver => 0;

    void PlayerDied(Entities.PlayerEntity player);

    /// <summary>The place of a character on the copy ended: he left by some road and cannot come back</summary>
    void PlaceEnded(uint character) { }

    /// <summary>Whether a player's step from one point to the other is closed now (a gate of the copy)</summary>
    bool Closed(int fromX, int fromY, int toX, int toY) => false;

    /// <summary>
    /// A character saved dead comes back to its place at the login: false when it has no deaths left (it goes to the exit, as a death that was the
    /// last one does), true when it stands at the entry alive
    /// </summary>
    bool MayComeBack(Entities.PlayerEntity player);

    /// <summary>A character of the copy dealt damage to a monster, healed or blessed a member</summary>
    void Acted();

    /// <summary>A metin stone of the copy asks to call <paramref name="count"/> monsters: false when the copy has too many already (the limit of a boss's call)</summary>
    bool MayCall(int count);

    /// <summary>A monster that a stone called: counted with the others, it carries nothing and gives the experience of a call</summary>
    void Called(Entities.MonsterEntity monster);

}
