namespace Pallasite.Game.World.Entities;

/// <summary>The rest a player has from monster stuns after one (<c>Game:Battle:MonsterStunRestSeconds</c>, our choice). Only the tick changes it</summary>
public partial class PlayerEntity
{
    private TimeSpan _monsterStunRestEnds;

    /// <summary>A monster stunned him a short while ago, or does now: no monster stuns him</summary>
    internal bool RestsFromMonsterStuns => HitClock < _monsterStunRestEnds;

    /// <summary>A monster's stun of <paramref name="stun"/> begins: the rest is counted from its end; a rest of 0 is none</summary>
    internal void RestFromMonsterStuns(TimeSpan stun, TimeSpan rest)
    {
        if (rest > TimeSpan.Zero) _monsterStunRestEnds = HitClock + stun + rest;
    }
}
