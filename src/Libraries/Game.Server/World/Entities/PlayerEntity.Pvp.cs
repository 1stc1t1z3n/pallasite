using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.Game.Skills;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

// The PvP mode and the mark (docs/design/combat/pvp-modes.md). Changed on the tick only: the command, a hit, the update.
public partial class PlayerEntity
{
    private readonly PvpOptions _pvpOptions;
    private EPvpMode _chosenMode = EPvpMode.PEACEFUL; // not saved: each login starts peaceful
    private ServerTimestamp? _markedUntil;
    private DateTimeOffset _markEnd; // the same end in UTC, for the save: the last one runs when the player has left the map

    /// <summary>
    /// Protected below the level whatever was chosen; the chosen mode from there; peaceful with the modes off. Read by every check of a hit,
    /// so worked out when what it depends on changes (<see cref="RefreshPvpMode"/>), not at each question
    /// </summary>
    public EPvpMode PvpMode { get; private set; } = EPvpMode.PEACEFUL;

    /// <summary>
    /// The mode again, after a change of the level, the guild or the choice. A guild mode of one who left his guild (or whose guild ended)
    /// becomes the peaceful one, not the free one
    /// </summary>
    internal void RefreshPvpMode()
    {
        if (_chosenMode == EPvpMode.GUILD && Player.GuildId is null) _chosenMode = EPvpMode.PEACEFUL;
        PvpMode = !_pvpOptions.Modes ? EPvpMode.PEACEFUL
            : Player.Level < _pvpOptions.ProtectBelowLevel ? EPvpMode.PROTECTED
            : _chosenMode;
    }

    private Map? _homeAsked; // the map the answer below is of: a change of map asks again
    private bool _atHome;

    /// <summary>On a map of its own kingdom (<see cref="PvpOptions.HomeMaps"/>): looked up once for each map he is on</summary>
    internal bool AtHome
    {
        get
        {
            var map = Map as Map;
            if (!ReferenceEquals(map, _homeAsked))
            {
                _homeAsked = map;
                _atHome = map is not null && _pvpOptions.HomeMaps.TryGetValue(map.Name, out var home) && home == Empire;
            }

            return _atHome;
        }
    }

    private Map? _foreignAsked; // the map and the kingdom the answer below is of
    private Pallasite.API.Game.Types.EEmpire _foreignFor;
    private bool _onForeignMap;

    /// <summary>The damage this player causes: the share of it when he stands on a map of another kingdom (<see cref="PvpOptions.ForeignMapDamagePercent"/>), looked up once for each map</summary>
    internal int ForeignMapDamage(int damage, Pallasite.API.Game.World.IMap? at)
    {
        var percent = _pvpOptions.ForeignMapDamagePercent;
        if (percent >= 100 || damage <= 0) return damage;
        var map = at as Map; // where the victim is: a poison or a fire goes on after its giver has moved
        if (!ReferenceEquals(map, _foreignAsked) || _foreignFor != Empire)
        {
            (_foreignAsked, _foreignFor) = (map, Empire);
            _onForeignMap = map is not null && _pvpOptions.HomeMaps.TryGetValue(map.Name, out var home) && home != Empire;
        }

        return _onForeignMap ? (int)(damage * (long)percent / 100) : damage;
    }

    /// <summary>
    /// The row of the affects that carries the mark through a warp, a portal or a relog: its end in UTC seconds, which
    /// the client never sees (beside the waits of the skills, <see cref="SavedAffectRows.CooldownBase"/>)
    /// </summary>
    internal const uint MarkRow = SavedAffectRows.Mark;

    private void AppendMark(List<AffectData> rows)
    {
        if (_markedUntil is null && !_markToRestore) return;
        var left = _markEnd - DateTimeOffset.UtcNow;
        if (left <= TimeSpan.Zero) return;
        var end = _markEnd.ToUnixTimeSeconds();
        rows.Add(new AffectData(MarkRow, 0, (int)Math.Min(end, int.MaxValue), 0, (int)Math.Ceiling(left.TotalSeconds), 0));
    }

    /// <summary>The mark goes on for what is left of it, worked out from its end now; one that ended while away is gone</summary>
    private void RestoreMark(AffectData row)
    {
        var left = TimeSpan.FromSeconds(row.Value - DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        if (!_pvpOptions.Modes || left <= TimeSpan.Zero) return;
        if (left > TimeSpan.FromSeconds(_pvpOptions.MarkSeconds)) left = TimeSpan.FromSeconds(_pvpOptions.MarkSeconds);
        _markEnd = DateTimeOffset.UtcNow.Add(left);
        _markToRestore = Marked = true;
    }

    /// <summary>Marked, or to be marked again at the first tick: one flag, read by every check of a hit</summary>
    public bool Marked { get; private set; }

    private bool _markToRestore; // read with the affects before the player is on its map: put on at its first tick

    internal PvpOptions PvpOptions => _pvpOptions;

    /// <summary>
    /// /pkmode: false when refused (the modes are off, an unknown mode, the protected one, or a level below the protection).
    /// The guild mode without a guild is the free one
    /// </summary>
    internal bool ChoosePvpMode(int mode)
    {
        if (!_pvpOptions.Modes || mode is < 0 or > (int)EPvpMode.GUILD || mode == (int)EPvpMode.PROTECTED) return false;
        if (Player.Level < _pvpOptions.ProtectBelowLevel)
        {
            this.SendText(Texts.PvpModes.TooLow, _pvpOptions.ProtectBelowLevel);
            return false;
        }

        var chosen = (EPvpMode)mode == EPvpMode.GUILD && Player.GuildId is null ? EPvpMode.FREE : (EPvpMode)mode;
        if (chosen == _chosenMode) return true;
        _chosenMode = chosen;
        RefreshPvpMode();
        this.SendCharacterUpdate();
        return true;
    }

    /// <summary>The hit its mode allowed marks it; a mark already on is not renewed (it lapses, the next such hit sets it again)</summary>
    internal void Mark()
    {
        if (Marked || Map is not Map map) return;
        _markedUntil = map.Clock.Advance(TimeSpan.FromSeconds(_pvpOptions.MarkSeconds));
        Marked = true;
        _markEnd = DateTimeOffset.UtcNow.AddSeconds(_pvpOptions.MarkSeconds);
        this.SendCharacterUpdate();
        SaveAffects(); // the mark goes with the player
    }

    /// <summary>At its time, on the tick, or at death: everyone who sees the player sees the name lose the mark</summary>
    private void Unmark()
    {
        if (!Marked) return;
        (_markedUntil, _markToRestore, Marked) = (null, false, false);
        this.SendCharacterUpdate();
        SaveAffects();
    }

    private void UpdateMark(ServerTimestamp now)
    {
        if (_markToRestore && Map is Map map)
        {
            _markToRestore = false;
            var left = _markEnd - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                Marked = false; // ended between the read and the first tick: nobody was shown it
                return;
            }

            _markedUntil = map.Clock.Advance(now, left);
            this.SendCharacterUpdate();
            return;
        }

        if (_markedUntil is { } until && now >= until) Unmark();
    }
}
