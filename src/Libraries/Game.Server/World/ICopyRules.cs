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

    /// <summary>Monsters of this vnum leave nothing on the ground here (the experience is as usual)</summary>
    bool NoDrops(Entities.MonsterEntity monster);

    void MonsterDied(Entities.MonsterEntity monster);

    void PlayerDied(Entities.PlayerEntity player);

    /// <summary>
    /// A character saved dead comes back to its place at the login: false when it has no deaths left (it goes to the exit, as a death that was the
    /// last one does), true when it stands at the entry alive
    /// </summary>
    bool MayComeBack(Entities.PlayerEntity player);

    /// <summary>"Restart here" of a dead player: false refuses (he lies there, and can still leave); else <paramref name="at"/> is where he stands up</summary>
    bool MayRestartHere(Entities.PlayerEntity player, out (int X, int Y) at);
}
