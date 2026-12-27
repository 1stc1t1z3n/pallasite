using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.Game;
using Pallasite.API.Features;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;

namespace Pallasite.Features.DailyEvent;

/// <summary>
/// Whether the event is on and until when; all of it on the tick. The calendar is asked once a second, so a server that
/// starts in the middle of the hour joins in, and several cores with the same schedule start and end together.
/// ponytail: /event acts on this core only; put it on the shared cache when a realm needs it on every core
/// </summary>
internal sealed class DailyEvent : IOn<PlayerEntered>, IModify<ItemDropChance>
{
    private readonly DailyEventOptions _options;
    private readonly TimeZoneInfo _zone;
    private readonly HashSet<string> _maps;
    private readonly IWorld _world;
    private readonly TimeProvider _time;
    private readonly IEventPeriods _periods;
    private readonly ILogger<DailyEvent> _logger;

    private DateTimeOffset _stoppedUntil; // a GM stopped this one: the calendar waits for the next
    private (long Since, TimeSpan Length)? _byStaff; // the one that is on, by the monotonic clock: moving the hour does not make it longer
    private DateOnly _staffDay; // in the zone of the players
    private int _staffMinutes; // that /event has used in that day

    public DailyEvent(IOptions<DailyEventOptions> options, IGameTimers timers, IWorld world, TimeProvider time,
        ILogger<DailyEvent> logger, IEventPeriods periods)
    {
        _options = options.Value;
        _zone = TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZone);
        _maps = new HashSet<string>(_options.Maps, StringComparer.OrdinalIgnoreCase);
        (_world, _time, _logger, _periods) = (world, time, logger, periods);
        timers.Every(TimeSpan.FromSeconds(1), Check);
        foreach (var map in _maps)
        {
            if (!world.FindMapsByName(map).Any(x => string.Equals(x.Name, map, StringComparison.OrdinalIgnoreCase)))
                logger.LogWarning("Features:{Feature}:Maps has {Map}, and this server has no map with that name: the event does nothing there",
                    DailyEventFeature.Id, map);
        }
    }

    /// <summary>The end of the event that is on, or null</summary>
    public DateTimeOffset? EndsAt { get; private set; }

    /// <summary>
    /// A GM starts it now, whatever the calendar says; false when it is on, or when it would pass <see cref="StaffMinutesLeft"/>
    /// </summary>
    public bool Start(int minutes)
    {
        if (EndsAt is not null || minutes > StaffMinutesLeft) return false;
        _byStaff = (_time.GetTimestamp(), TimeSpan.FromMinutes(minutes));
        _staffDay = Today;
        Begin(_time.GetUtcNow().AddMinutes(minutes));
        return true;
    }

    /// <summary>What /event may still use today on this core. An event counts in the day it starts, by the minutes it was on</summary>
    public int StaffMinutesLeft
    {
        get
        {
            if (EndsAt is null && Today != _staffDay) _staffMinutes = 0;
            return Math.Max(0, _options.StaffMinutesPerDay - _staffMinutes);
        }
    }

    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _zone).DateTime);

    /// <summary>A GM ends it, and the rest of the hour of the calendar too; false when it is off</summary>
    public bool Stop()
    {
        if (EndsAt is null) return false;
        var now = _time.GetUtcNow();
        _stoppedUntil = Scheduled(now) ?? now;
        End();
        return true;
    }

    public int Percent(in ItemDropChance e) =>
        EndsAt is not null && (_maps.Count == 0 || (e.Monster.Map is { } map && _maps.Contains(map.Name)))
            ? _options.ItemDropPercent
            : 0;

    public void On(in PlayerEntered e)
    {
        if (EndsAt is { } end) e.Player.SendText(DailyEventTexts.IsOn, Local(end));
    }

    /// <summary>The hour of the end where the server's players are</summary>
    public string Local(DateTimeOffset time) =>
        TimeZoneInfo.ConvertTime(time, _zone).ToString("HH:mm", CultureInfo.InvariantCulture);

    private void Check()
    {
        var now = _time.GetUtcNow();
        if (_byStaff is { } staff)
        {
            if (_time.GetElapsedTime(staff.Since) >= staff.Length) End();
        }
        else if (EndsAt is { } end)
        {
            if (now >= end) End();
        }
        else if (now >= _stoppedUntil && Scheduled(now) is { } until)
        {
            Begin(until);
        }
    }

    /// <summary>The end of the hour of the calendar that <paramref name="now"/> is in, or null</summary>
    internal DateTimeOffset? Scheduled(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, _zone).DateTime);
        foreach (var time in _options.Schedule)
        {
            // yesterday too: it may cross midnight
            for (var day = today; day >= today.AddDays(-1); day = day.AddDays(-1))
            {
                if (time.Days.Count > 0 && !time.Days.Contains(day.DayOfWeek)) continue;
                var local = day.ToDateTime(time.Start);
                var start = new DateTimeOffset(local, _zone.GetUtcOffset(local));
                var end = start.AddMinutes(time.Minutes); // real minutes, also in the night the clocks change
                if (time.Period is { } period)
                {
                    if (!_periods.TryGet(period, out var from, out var to) || now < from || now >= to) continue;
                    if (to < end) end = to; // it ends with its period
                }

                if (now >= start && now < end) return end.ToUniversalTime();
            }
        }

        return null;
    }

    private void Begin(DateTimeOffset end)
    {
        EndsAt = end;
        _logger.LogInformation("The daily event is on until {End}", end);
        Announce((_maps.Count == 0 ? DailyEventTexts.Began : DailyEventTexts.BeganOnSomeMaps)
            .Line(_options.ItemDropPercent, Local(end)));
    }

    private void End()
    {
        EndsAt = null;
        if (_byStaff is { } staff)
        {
            // a started minute counts whole: starting and stopping in a loop uses the day too
            _staffMinutes += (int)Math.Ceiling(Math.Min(_time.GetElapsedTime(staff.Since).TotalMinutes, staff.Length.TotalMinutes));
            _byStaff = null;
        }

        _logger.LogInformation("The daily event is over");
        Announce(DailyEventTexts.Ended.Line());
    }

    private void Announce(in TextLine line)
    {
        var pt = new ChatOutcoming { MessageType = ChatMessageType.NOTICE, Message = line.Pt };
        var en = new ChatOutcoming { MessageType = ChatMessageType.NOTICE, Message = line.En };
        foreach (var player in _world.GetPlayers())
        {
            player.Connection.Send(player.Language == Language.En ? en : pt);
        }
    }
}
