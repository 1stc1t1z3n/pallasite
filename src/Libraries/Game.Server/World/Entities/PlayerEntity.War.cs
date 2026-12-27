using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// What the grounds of the kingdom war refuse (docs/design/kingdom-war.md): duels, trade and travel; a private shop is refused in every copy
public partial class PlayerEntity
{
    internal bool InWar => Map is Pallasite.Game.World.Map { ForWar: true };

    /// <summary>True, with a line, when he is on a war ground</summary>
    internal bool RefuseInWar()
    {
        if (!InWar) return false;
        this.SendText(Texts.KingdomWar.NotHere);
        return true;
    }
}
