namespace Pallasite.Game.PlayerUtils;

/// <summary>What the character does, for the natural recovery: the most active thing in the last 3 seconds</summary>
public enum RecoveryState
{
    /// <summary>None of the below for 3 seconds</summary>
    Resting,

    /// <summary>A step, a skill that is not an attack, or a blow received (being hit counts as moving, never as attacking)</summary>
    Moving,

    /// <summary>A blow, a combo step, a shot or an attacking skill of his own: this wins over the others</summary>
    Attacking
}

/// <summary>
/// The natural recovery of a player: every 3 seconds a whole number made of a flat part and a percent of the maximum, cut down at each step. The
/// regeneration bonus of the items is added on top by the caller (<see cref="BonusRules.Regen"/>)
/// </summary>
internal static class NaturalRecovery
{
    /// <summary>The time between two recoveries</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    /// <summary>How long ago the last act still counts for the state</summary>
    public static readonly TimeSpan Memory = TimeSpan.FromSeconds(3);

    /// <summary>Life: 15 + 5 % resting, 15 + 1 % otherwise; the same for every class</summary>
    public static int Hp(long max, RecoveryState state) => 15 + (int)(max * (state == RecoveryState.Resting ? 5 : 1) / 100);

    /// <summary>
    /// Spirit. A shaman and a sura of the magic path: attacking 2 + 1 %, moving 3 + 2 %, resting 10 + 3 %. The others: attacking 2 + 0.5 %, moving
    /// 2 + 1 %, resting 2 + 1 % while the life is not full and 9 + 1 % when it is
    /// </summary>
    public static int Sp(long max, RecoveryState state, bool magic, bool hpFull)
    {
        if (magic)
            return state switch
            {
                RecoveryState.Attacking => 2 + (int)(max / 100),
                RecoveryState.Moving => 3 + (int)(max * 2 / 100),
                _ => 10 + (int)(max * 3 / 100)
            };

        return state switch
        {
            RecoveryState.Attacking => 2 + (int)(max * 5 / 1000),
            RecoveryState.Moving => 2 + (int)(max / 100),
            _ => hpFull ? 9 + (int)(max / 100) : 2 + (int)(max / 100)
        };
    }
}
