using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// The PvP mode and the mark (docs/design/pvp-modes.md). Changed on the tick only: the command, a hit, the update.
public partial class PlayerEntity
{
    private readonly PvpOptions _pvpOptions;
    private EPvpMode _chosenMode = EPvpMode.PEACEFUL; // not saved: each login starts peaceful
    private ServerTimestamp? _markedUntil;

    /// <summary>Protected below the level whatever was chosen; the chosen mode from there; peaceful with the modes off</summary>
    public EPvpMode PvpMode => !_pvpOptions.Modes ? EPvpMode.PEACEFUL
        : Player.Level < _pvpOptions.ProtectBelowLevel ? EPvpMode.PROTECTED
        : _chosenMode;

    public bool Marked => _markedUntil is not null;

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
        if (_markedUntil is not null || Map is not Map map) return;
        _markedUntil = map.Clock.Advance(TimeSpan.FromSeconds(_pvpOptions.MarkSeconds));
        this.SendCharacterUpdate();
    }

    /// <summary>At its time, on the tick, or at death: everyone who sees the player sees the name lose the mark</summary>
    private void Unmark()
    {
        if (_markedUntil is null) return;
        _markedUntil = null;
        this.SendCharacterUpdate();
    }

    private void UpdateMark(ServerTimestamp now)
    {
        if (_markedUntil is { } until && now >= until) Unmark();
    }
}
