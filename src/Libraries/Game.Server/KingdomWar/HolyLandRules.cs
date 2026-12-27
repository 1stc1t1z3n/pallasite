using Pallasite.Game.World.Entities;

namespace Pallasite.Game.KingdomWar;

/// <summary>The Holy Land of a war: who of it may be hit, and the falls, which its kingdom's fighter counts</summary>
internal sealed class HolyLandRules(KingdomWarService war, KingdomWarOptions options) : WarGroundRules(options)
{
    private readonly KingdomWarOptions _options = options;

    /// <summary>Every gate is open or its kingdom out: from then on the kingdoms may hit each other</summary>
    public bool Fighting { get; set; }

    public override bool Silences(PlayerEntity player) => Ended || war.IsOut(player.Empire);

    public override void MonsterDied(MonsterEntity monster) => war.LandMonsterDied(monster);

    public override void PlayerDied(PlayerEntity player) => war.FellOnLand(player);

    /// <summary>Who logged out fallen logs in at his kingdom's start, up as after a fall</summary>
    public override bool MayComeBack(PlayerEntity player)
    {
        player.ProtectAtLogin = _options.ProtectSeconds;
        return true;
    }
}
