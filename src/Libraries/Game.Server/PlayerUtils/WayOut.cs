using Pallasite.API.Game.Types.Monsters;

namespace Pallasite.Game.PlayerUtils;

/// <summary>The anti flags that each way an item can leave its owner asks. One place, so a test can hold the flags the server binds to a quest's drop against every way out</summary>
internal static class WayOut
{
    public const uint Trade = (uint)EAntiFlags.GIVE;
    public const uint Sale = (uint)EAntiFlags.SELL;
    public const uint Storage = (uint)EAntiFlags.SAFEBOX;
    public const uint PrivateShop = (uint)(EAntiFlags.GIVE | EAntiFlags.MYSHOP);
    public const uint Market = (uint)(EAntiFlags.GIVE | EAntiFlags.MYSHOP);
    public const uint Ground = (uint)(EAntiFlags.DROP | EAntiFlags.GIVE);
    public const uint Death = Ground | (uint)EAntiFlags.PK_DROP;
}
