using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.World.Entities;

// What the client shows of a marriage (docs/design/marriage.md, section 5)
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

        var where = service.OnlinePartnerOf(this) is not { LeftTheGame: false } partner ? Lover.Offline : partner.Map == Map ? Lover.Near : Lover.Far;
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
