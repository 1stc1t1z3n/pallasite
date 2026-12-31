using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// What the grounds of the kingdom war refuse (docs/design/combat/kingdom-war.md): duels, trade and travel; a private shop is refused in every copy
public partial class PlayerEntity
{
    internal bool InWar => Map is Pallasite.Game.World.Map { ForWar: true };

    /// <summary>On a war ground with his kingdom out, or the war over: no blow or skill of his reaches anything</summary>
    internal bool HitsNothing => Invisible || Map is Pallasite.Game.World.Map { Rules: KingdomWar.WarGroundRules rules } && rules.Silences(this);

    /// <summary>True, with a line, when he is on a war ground</summary>
    internal bool RefuseInWar()
    {
        if (!InWar) return false;
        this.SendText(Texts.KingdomWar.NotHere);
        return true;
    }
}
