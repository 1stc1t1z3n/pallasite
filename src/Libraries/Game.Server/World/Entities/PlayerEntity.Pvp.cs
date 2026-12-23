using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.Game.Skills;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

// The PvP mode and the mark (docs/design/pvp-modes.md). Changed on the tick only: the command, a hit, the update.
public partial class PlayerEntity
{
    private readonly PvpOptions _pvpOptions;
    private EPvpMode _chosenMode = EPvpMode.PEACEFUL; // not saved: each login starts peaceful
    private ServerTimestamp? _markedUntil;
    private DateTimeOffset _markEnd; // the same end in UTC, for the save: the last one runs when the player has left the map

    /// <summary>Protected below the level whatever was chosen; the chosen mode from there; peaceful with the modes off</summary>
    public EPvpMode PvpMode => !_pvpOptions.Modes ? EPvpMode.PEACEFUL
        : Player.Level < _pvpOptions.ProtectBelowLevel ? EPvpMode.PROTECTED
        : _chosenMode == EPvpMode.GUILD && Player.GuildId is null ? EPvpMode.PEACEFUL
        : _chosenMode;

    /// <summary>The guild mode of one who left his guild (or whose guild ended) is the peaceful one, not the free one</summary>
    private void LeftTheGuildsMode()
    {
        if (_chosenMode == EPvpMode.GUILD && Player.GuildId is null) _chosenMode = EPvpMode.PEACEFUL;
    }

    /// <summary>
    /// The row of the affects that carries the mark through a warp, a portal or a relog: its end in UTC seconds, which
    /// the client never sees (beside the waits of the skills, <see cref="PlayerSkills.CooldownRowBase"/>)
    /// </summary>
    internal const uint MarkRow = 0xFF00;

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
        _markToRestore = true;
    }

    public bool Marked => _markedUntil is not null || _markToRestore;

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
        this.SendCharacterUpdate();
        return true;
    }

    /// <summary>The hit its mode allowed marks it; a mark already on is not renewed (it lapses, the next such hit sets it again)</summary>
    internal void Mark()
    {
        if (Marked || Map is not Map map) return;
        _markedUntil = map.Clock.Advance(TimeSpan.FromSeconds(_pvpOptions.MarkSeconds));
        _markEnd = DateTimeOffset.UtcNow.AddSeconds(_pvpOptions.MarkSeconds);
        this.SendCharacterUpdate();
        SaveAffects(); // the mark goes with the player
    }

    /// <summary>At its time, on the tick, or at death: everyone who sees the player sees the name lose the mark</summary>
    private void Unmark()
    {
        if (!Marked) return;
        (_markedUntil, _markToRestore) = (null, false);
        this.SendCharacterUpdate();
        SaveAffects();
    }

    private void UpdateMark(ServerTimestamp now)
    {
        if (_markToRestore && Map is Map map)
        {
            _markToRestore = false;
            var left = _markEnd - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero) return;
            _markedUntil = map.Clock.Advance(now, left);
            this.SendCharacterUpdate();
            return;
        }

        if (_markedUntil is { } until && now >= until) Unmark();
    }
}
