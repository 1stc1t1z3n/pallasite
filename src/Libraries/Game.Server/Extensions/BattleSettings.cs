using Microsoft.Extensions.Options;

namespace Pallasite.Game.Extensions;

/// <summary>
/// The battle options of the last valid configuration, read on every monster hit inside the tick: kept in fields of
/// their own, filled when the monitor tells of a change. A refused reload is logged once, by the monitor's cache
/// (<see cref="LastValidOptionsCache{TOptions}"/>), which hands on the values before it. At start an invalid value
/// still fails (ValidateOnStart, and the first read here).
/// </summary>
public sealed class BattleSettings : IDisposable
{
    private readonly IDisposable? _registration;
    private volatile int _mobDamageRate;
    private volatile bool _mobAttackSpeed;
    private volatile int _minAttackIntervalMs;

    public BattleSettings(IOptionsMonitor<GameOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Keep(options.CurrentValue.Battle);
        _registration = options.OnChange(x => Keep(x.Battle));
    }

    /// <summary>Percent of a monster's hit on a player (<see cref="BattleOptions.MobDamageRate"/>)</summary>
    public int MobDamageRate => _mobDamageRate;

    /// <summary>Monsters hit at their attack motion's pace (<see cref="BattleOptions.MobAttackSpeed"/>)</summary>
    public bool MobAttackSpeed => _mobAttackSpeed;

    /// <summary>The least time between two blows of a monster at attack speed 100 (<see cref="BattleOptions.MinAttackIntervalMs"/>)</summary>
    public int MinAttackIntervalMs => _minAttackIntervalMs;

    private void Keep(BattleOptions battle)
    {
        _mobDamageRate = battle.MobDamageRate;
        _mobAttackSpeed = battle.MobAttackSpeed;
        _minAttackIntervalMs = battle.MinAttackIntervalMs;
    }

    public void Dispose() => _registration?.Dispose();
}
