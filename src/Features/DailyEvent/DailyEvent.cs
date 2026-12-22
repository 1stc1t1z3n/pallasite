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
    private readonly ILogger<DailyEvent> _logger;

    private DateTimeOffset _stoppedUntil; // a GM stopped this one: the calendar waits for the next

    public DailyEvent(IOptions<DailyEventOptions> options, IGameTimers timers, IWorld world, TimeProvider time,
        ILogger<DailyEvent> logger)
    {
        _options = options.Value;
        _zone = TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZone);
        _maps = new HashSet<string>(_options.Maps, StringComparer.OrdinalIgnoreCase);
        (_world, _time, _logger) = (world, time, logger);
        timers.Every(TimeSpan.FromSeconds(1), Check);
    }

    /// <summary>The end of the event that is on, or null</summary>
    public DateTimeOffset? EndsAt { get; private set; }

    /// <summary>A GM starts it now, whatever the calendar says; false when it is on</summary>
    public bool Start(int minutes)
    {
        if (EndsAt is not null) return false;
        Begin(_time.GetUtcNow().AddMinutes(minutes));
        return true;
    }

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
        if (EndsAt is { } end)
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
