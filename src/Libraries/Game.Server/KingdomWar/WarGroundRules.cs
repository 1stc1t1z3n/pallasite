using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.KingdomWar;

/// <summary>What a war ground asks of the world: the level at a login, and that a fall costs nothing. The Holy Land has these; an access ground adds its own</summary>
internal class WarGroundRules(KingdomWarOptions options) : ICopyRules
{
    /// <summary>A level gained on the grounds changes nothing, so only one that is now under the war's levels is sent home</summary>
    public bool Admits(PlayerEntity player) => !Ended && player.GetPoint(EPoint.LEVEL) >= options.MinLevel;

    /// <summary>The war is over: who logs in goes where he came from</summary>
    public bool Ended { get; set; }

    /// <summary>His blows reach nothing and no player hits him: the war is over, or his kingdom is out of it, and he waits to be moved</summary>
    public virtual bool Silences(PlayerEntity player) => Ended;

    public int ExperiencePercentOf(MonsterEntity monster) => options.ExperiencePercent;

    public bool NoDrops(MonsterEntity monster) => !options.MonsterDrops;

    public int? DeathLossPercent => 0;

    public virtual void MonsterDied(MonsterEntity monster)
    {
    }

    public virtual void PlayerDied(PlayerEntity player)
    {
    }

    public virtual bool MayComeBack(PlayerEntity player) => true;

    public void Acted()
    {
    }

    public bool MayCall(int count) => true;

    public void Called(MonsterEntity monster)
    {
    }
}
