using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// What the client shows of a marriage (docs/design/social/marriage.md, section 5)
public partial class PlayerEntity
{
    private enum Lover : byte
    {
        Unsaid,
        Offline,
        Far,
        Near,
    }

    /// <summary>What the client was told last: whose heart, its number and where that one is</summary>
    private (uint Partner, byte Points, Lover Where) _heart;

    /// <summary>The icon of the time in which love grows faster: an affect with the seconds left and no bonus</summary>
    private const uint FeatherAffect = 505;

    private bool _featherShown;

    /// <summary>
    /// Every second, on the tick: the icon goes up when a Feather of Lovers is worn (also at each entry into the game) and comes down when it no longer is. It
    /// only shows: the faster love is <see cref="SpecialGains.LoveFeather"/>. Death and divorce leave it
    /// </summary>
    internal void TellTheFeather()
    {
        if (_specialGains.LoveFeather == _featherShown) return;
        _featherShown = _specialGains.LoveFeather;
        if (_featherShown) Connection.Send(new AffectAdd { Type = FeatherAffect, Duration = FeatherSeconds() });
        else Connection.Send(new AffectRemove { Type = FeatherAffect });
    }

    private int FeatherSeconds()
    {
        foreach (var slot in SpecialSlots)
        {
            if (Inventory.EquipmentWindow.GetItem(slot) is not { } item || _special.Find(item.ItemId) is not { Effect: SpecialItemEffect.LoveFeather } ||
                _itemManager.GetItem(item.ItemId) is not { } proto) continue;
            var sockets = item.Sockets;
            switch (ClockOf(proto))
            {
                case SpecialClock.Wear:
                    return Math.Max(0, (sockets[2] > 0 ? sockets[2] : proto.Values[0]) * 60 - sockets[1]);
                case SpecialClock.Real:
                    return (int)Math.Max(0, sockets[2] - _time.GetUtcNow().ToUnixTimeSeconds());
            }
        }

        return 365 * 24 * 60 * 60; // an item with no time: as long as it is worn
    }

    /// <summary>
    /// An item just went on, shown once to the wearer and all in sight: a sash, and the amulet, married or not, when the operator has it among the
    /// lovers' items
    /// </summary>
    private void ShowPutOn(ItemInstance item)
    {
        if (_itemManager.GetItem(item.ItemId) is { } worn && Sash.IsSash(worn)) SendSpecialEffect(ESpecialEffect.SASH_PUT_ON);

        if (item.ItemId == Services.GetRequiredService<MarriageService>().Options.LoversAmulet && _special.Find(item.ItemId) is { } kind && default(SpecialGains).With(kind.Effect, kind.Percent).LoverItems != 0)
        {
            SendSpecialEffect(ESpecialEffect.LOVERS_AMULET);
        }
    }

    /// <summary>
    /// Every second, on the tick: tells the client what changed of the marriage since the last time, and nothing otherwise. A login, a wedding, a partner
    /// coming or going and a divorce are all seen here
    /// </summary>
    internal void TellTheHeart()
    {
        if (Marriage is not { State: MarriageState.Married } view)
        {
            if (_heart.Partner == 0) return;
            _heart = default;
            this.SendChatCommand("lover_divorce");
            return;
        }

        var service = Services.GetRequiredService<MarriageService>();
        var points = (byte)Math.Clamp(service.PointsOf(this), 0, 100);
        if (_heart.Partner != view.PartnerId)
        {
            _heart = (view.PartnerId, points, Lover.Unsaid);
            Connection.Send(new LoverInfo { Name = view.PartnerName, Points = points });
        }
        else if (_heart.Points != points)
        {
            _heart.Points = points;
            Connection.Send(new LovePointUpdate { Points = points });
        }

        var where = service.OnlinePartnerOf(this) is not { LeftTheGame: false } partner ? Lover.Offline : !partner.Hidden && partner.Map == Map ? Lover.Near : Lover.Far; // hidden is never near, as the ring answers away
        if (where == _heart.Where) return;
        if (where == Lover.Offline)
        {
            this.SendChatCommand("lover_logout");
        }
        else
        {
            if (_heart.Where is Lover.Unsaid or Lover.Offline) this.SendChatCommand("lover_login");
            this.SendChatCommand(where == Lover.Near ? "lover_near" : "lover_far");
        }

        _heart.Where = where;
    }
}
