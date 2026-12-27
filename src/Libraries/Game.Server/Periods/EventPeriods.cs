using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;

namespace Pallasite.Game.Periods;

/// <summary>
/// Which periods are on; all of it on the tick. The clock is asked once a second, like the daily event, so they begin and
/// end without a restart and a server that starts inside one joins it
/// </summary>
internal sealed class EventPeriods : IEventPeriods
{
    private readonly Dictionary<string, (DateTimeOffset Start, DateTimeOffset End)> _periods = new(StringComparer.OrdinalIgnoreCase);
    private readonly PeriodsOptions _options;
    private readonly TimeZoneInfo _zone;
    private readonly HashSet<string> _on = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _time;
    private readonly ILogger<EventPeriods> _logger;
    private IWorld? _world;
    private (DateTimeOffset Now, long At)? _checked;

    public EventPeriods(IOptions<GameOptions> options, TimeProvider time, ILogger<EventPeriods> logger)
    {
        _options = options.Value.Periods;
        _zone = TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZone);
        (_time, _logger) = (time, logger);
        foreach (var (name, dates) in _options.Dates)
        {
            PeriodsOptions.TryParse(dates.Start, _zone, out var start);
            PeriodsOptions.TryParse(dates.End, _zone, out var end);
            _periods.Add(name, (start, end));
        }
    }

    /// <summary>
    /// The drops that count now, as common drops of no rank and by the level of the monster; empty outside the periods, so
    /// that is all a kill looks at
    /// </summary>
    public CommonDropEntry[] Drops { get; private set; } = [];

    /// <summary>Every item a period drops, on or not</summary>
    public IEnumerable<uint> NamedItems => _options.Drops.Select(x => x.Item);

    public bool TryGet(string name, out DateTimeOffset start, out DateTimeOffset end)
    {
        var found = _periods.TryGetValue(name, out var period);
        (start, end) = period;
        return found;
    }

    /// <summary>At the start of the server, with the items read: a drop of an item there is not stops it</summary>
    public void Start(IWorld world, IGameTimers timers, IItemManager items)
    {
        foreach (var drop in _options.Drops)
        {
            if (items.GetItem(drop.Item) is null)
                throw new FatalLoadException($"Game:Periods:Drops: the item {drop.Item} (period '{drop.Period}') is not an item of the table");
        }

        if (_periods.Count == 0) return;
        _world = world;
        timers.Every(TimeSpan.FromSeconds(1), Check);
        Check();
    }

    /// <summary>A clock that is set anew begins or ends a period early, and nothing else would say why</summary>
    private void WatchClock(DateTimeOffset now)
    {
        var at = _time.GetTimestamp();
        if (_checked is var (last, then) && now - last - _time.GetElapsedTime(then, at) is var jump && jump.Duration() >= TimeSpan.FromMinutes(1))
            _logger.LogWarning("The clock of the server moved by {Jump}, to {Now}: a period may have begun or ended by it", jump, now);
        _checked = (now, at);
    }

    private void Check()
    {
        var now = _time.GetUtcNow();
        WatchClock(now);
        var changed = false;
        foreach (var (name, (start, end)) in _periods)
        {
            if (now >= start && now < end)
            {
                if (!_on.Add(name)) continue;
                _logger.LogInformation("The period {Period} is on until {End}", name, end);
                Announce(Texts.Periods.Began.Line(
                    TimeZoneInfo.ConvertTime(end, _zone).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture)));
            }
            else
            {
                if (!_on.Remove(name)) continue;
                _logger.LogInformation("The period {Period} is over", name);
                Announce(Texts.Periods.Ended.Line());
            }

            changed = true;
        }

        if (!changed) return;
        // 100 % of a table is the whole dice range (DropProvider.DropRange), in hundredths
        Drops =
        [
            .. _options.Drops.Where(x => _on.Contains(x.Period)).Select(x =>
                new CommonDropEntry(x.MinLevel, x.MaxLevel, x.Item, (float)(x.Chance * DropProvider.DropRange / 100)))
        ];
    }

    private void Announce(in TextLine line)
    {
        var pt = new ChatOutcoming { MessageType = ChatMessageType.NOTICE, Message = line.Pt };
        var en = new ChatOutcoming { MessageType = ChatMessageType.NOTICE, Message = line.En };
        foreach (var player in _world!.GetPlayers())
        {
            player.Connection.Send(player.Language == Language.En ? en : pt);
        }
    }
}
