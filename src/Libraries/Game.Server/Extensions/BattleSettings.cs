using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Pallasite.Game.Extensions;

/// <summary>
/// The battle options of the last valid configuration, read on every monster hit inside the tick. After a reload
/// with an invalid value, <see cref="IOptionsMonitor{TOptions}.CurrentValue"/> throws an
/// <see cref="OptionsValidationException"/> on every read; this keeps the value before it and logs a warning. At
/// start an invalid value still fails (ValidateOnStart, and the first read here).
/// </summary>
public sealed class BattleSettings : IDisposable
{
    private readonly IOptionsFactory<GameOptions> _factory;
    private readonly ILogger<BattleSettings> _logger;
    private readonly IDisposable[] _registrations;
    private volatile int _mobDamageRate;
    private volatile bool _mobAttackSpeed;
    private volatile int _minAttackIntervalMs;

    public BattleSettings(IOptions<GameOptions> options, IOptionsFactory<GameOptions> factory,
        IEnumerable<IOptionsChangeTokenSource<GameOptions>> sources, ILogger<BattleSettings> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _factory = factory;
        _logger = logger;
        _mobDamageRate = options.Value.Battle.MobDamageRate;
        _mobAttackSpeed = options.Value.Battle.MobAttackSpeed;
        _minAttackIntervalMs = options.Value.Battle.MinAttackIntervalMs;
        // the configuration's own change tokens, not the monitor's OnChange: the monitor never calls its listeners
        // with a value that failed validation, so a refused reload would go unseen
        _registrations = [.. sources.Select(x => ChangeToken.OnChange(x.GetChangeToken, Reload))];
    }

    /// <summary>Percent of a monster's hit on a player (<see cref="BattleOptions.MobDamageRate"/>)</summary>
    public int MobDamageRate => _mobDamageRate;

    /// <summary>Monsters hit at their attack motion's pace (<see cref="BattleOptions.MobAttackSpeed"/>)</summary>
    public bool MobAttackSpeed => _mobAttackSpeed;

    /// <summary>The least time between two blows of a monster at attack speed 100 (<see cref="BattleOptions.MinAttackIntervalMs"/>)</summary>
    public int MinAttackIntervalMs => _minAttackIntervalMs;

    private void Reload()
    {
        try
        {
            var battle = _factory.Create(Options.DefaultName).Battle;
            _mobDamageRate = battle.MobDamageRate;
            _mobAttackSpeed = battle.MobAttackSpeed;
            _minAttackIntervalMs = battle.MinAttackIntervalMs;
        }
        catch (OptionsValidationException e)
        {
            _logger.LogWarning(e, "Configuration reload refused, the mob damage rate stays {Rate}: {Reason}",
                _mobDamageRate, e.Message);
        }
    }

    public void Dispose()
    {
        foreach (var registration in _registrations)
        {
            registration.Dispose();
        }
    }
}
