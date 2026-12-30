using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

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

    /// <summary>A spawn file's person this near (in the units of the files) is the one the period asks for</summary>
    private const int SameSpot = 10;

    /// <summary>The entries that are one person at one spot (<see cref="SameSpot"/>): he stands once, until the last of their periods ends</summary>
    private readonly List<List<PeriodPerson>> _spots = [];

    /// <summary>Who is there by a period; null when the map has him from its spawn files, or is not of this process</summary>
    private readonly Dictionary<List<PeriodPerson>, MonsterEntity?> _standing = [];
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

        foreach (var person in _options.People)
        {
            var spot = _spots.Find(s => s[0].Person == person.Person && string.Equals(s[0].Map, person.Map, StringComparison.OrdinalIgnoreCase) &&
                                        Math.Abs(s[0].X - person.X) <= SameSpot && Math.Abs(s[0].Y - person.Y) <= SameSpot);
            if (spot is null) _spots.Add([person]);
            else spot.Add(person);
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

    /// <summary>At the start of the server, with the items, the monsters and the maps read: a drop of an item there is not, or a person who is no NPC, stops it</summary>
    public void Start(IWorld world, IGameTimers timers, IItemManager items, IMonsterManager? monsters = null)
    {
        foreach (var person in _options.People)
        {
            if (monsters is not null && monsters.GetMonster(person.Person) is not { Type: EEntityType.NPC })
                throw new FatalLoadException($"Game:Periods:People: {person.Person} (period '{person.Period}') is not an NPC of the monsters' table");
            if (world.GetMapByName(person.Map) is not Map map)
                _logger.LogWarning("Game:Periods:People: the map {Map} is not a map of this process", person.Map);
            else if (!map.IsPositionInside(At(map, person).X, At(map, person).Y))
                throw new FatalLoadException($"Game:Periods:People: {person.X}, {person.Y} is not inside the map {person.Map}");
        }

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

    private static (int X, int Y) At(Map map, PeriodPerson person) => Dungeons.DungeonManager.Corner(map, person.X, person.Y);

    /// <summary>Each process, so each channel, places its own on the maps it runs. Nothing is saved: a start inside the period places him again</summary>
    private void PlacePeople(DateTimeOffset now)
    {
        foreach (var spot in _spots)
        {
            var on = spot.Find(p => now >= _periods[p.Period].Start && now < _periods[p.Period].End.AddDays(p.DaysAfter));
            if (on is not null)
            {
                if (!_standing.ContainsKey(spot)) _standing.Add(spot, Place(on));
            }
            else if (_standing.Remove(spot, out var npc) && npc?.Map is Map map && map.GetEntity(npc.Vid) == npc) // a /purge may have taken him
            {
                map.DespawnEntity(npc);
            }
        }
    }

    private MonsterEntity? Place(PeriodPerson person)
    {
        if (_world!.GetMapByName(person.Map) is not Map map) return null;
        var world = (World.World)_world;
        if (map.SpawnPoints.Any(s => Math.Abs(s.X - person.X) <= SameSpot && Math.Abs(s.Y - person.Y) <= SameSpot &&
                                     PartyFinding.FinderCatalogue.Spawned(s, world.GetGroup, world.GetGroupCollection).Contains(person.Person)))
        {
            return null;
        }

        var at = At(map, person);
        var npc = map.SpawnAt(person.Person, at.X, at.Y);
        if (npc is not null) npc.Rotation = person.Direction == 0 ? System.Security.Cryptography.RandomNumberGenerator.GetInt32(360) : 45 * (person.Direction - 1);
        return npc;
    }

    private void Check()
    {
        var now = _time.GetUtcNow();
        WatchClock(now);
        PlacePeople(now);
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
