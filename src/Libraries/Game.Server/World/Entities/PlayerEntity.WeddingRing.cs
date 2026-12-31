using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;

namespace Pallasite.Game.World.Entities;

// The Wedding Ring (docs/design/social/marriage.md, part M7): used from the bag, takes the user to his partner. The item 70302 does the same. Every refusal is asked before the MP is spent, and the MP
// is taken in the same tick step as the move. The ring is never used up.
public partial class PlayerEntity
{
    /// <summary>Uses the Wedding Ring: to the partner's side, on the same map or on another of this process. Says why not, spends nothing, on any refusal</summary>
    internal void UseWeddingRing()
    {
        _simulation?.AssertTick();
        var options = Services.GetRequiredService<IOptions<GameOptions>>().Value.Marriage;
        if (RefuseUnreadMarriage()) return;
        if (Marriage is not { } view)
        {
            this.SendText(Texts.Marriage.NoPair);
            return;
        }

        var partner = Services.GetRequiredService<MarriageService>().OnlinePartnerOf(view.PartnerId);
        // a partner who is hidden, in a match (an arena) or on a guild-war field is answered as away, whatever the maps list says
        if (partner is null || partner.LeftTheGame || partner.Map is not { } there || Map is not { } here || partner.Hidden || partner.InMatch || partner.InGuildWar)
        {
            this.SendText(Texts.Marriage.RingAway, view.PartnerName);
            return;
        }

        if (Dead || partner.Dead)
        {
            this.SendText(Texts.Marriage.RingDead);
            return;
        }

        if (InMatch || InDuel || partner.InDuel || InGuildWar || InFight(_travel.FightSeconds) || partner.InFight(_travel.FightSeconds))
        {
            this.SendText(Texts.Marriage.RingFighting);
            return;
        }

        // a copy refuses by being a copy, wherever the ring is used from or to
        if (CopyPlace is not null || here is Map { IsCopy: true } || options.RingRefusedMaps.Contains(here.Name, StringComparer.OrdinalIgnoreCase))
        {
            this.SendText(Texts.Marriage.RingHere);
            return;
        }

        if (partner.CopyPlace is not null || there is Map { IsCopy: true } || options.RingRefusedMaps.Contains(there.Name, StringComparer.OrdinalIgnoreCase))
        {
            this.SendText(Texts.Marriage.RingThere, view.PartnerName);
            return;
        }

        if (options.RingLevelMaps.TryGetValue(there.Name, out var needed) && GetPoint(EPoint.LEVEL) < needed)
        {
            this.SendText(Texts.Marriage.RingLevel, (int)needed);
            return;
        }

        var cost = (uint)(GetPoint(EPoint.MAX_SP) * (long)options.RingMpPercent / 100);
        if (Mana < cost)
        {
            this.SendText(Texts.Marriage.RingNoMp, (int)cost);
            return;
        }

        var sameMap = ReferenceEquals(here, there);
        int x = partner.PositionX, y = partner.PositionY;
        // the limits of the scrolls of return (a window open, a fight just now, a map that is closed) and the place beside him
        if (WhyNotTravel(onlyFor: EEmpire.NEUTRAL, minLevel: sameMap ? (byte)0 : MapMinLevel(there.Name), afterFight: true, inside: sameMap) is { } why)
        {
            if (why.Text is { } text) this.SendText(text, why.Argument);
            return;
        }

        if (!sameMap)
        {
            if (!MayEnter(there.Name))
            {
                this.SendText(Texts.Travel.MapClosed);
                return;
            }

            if (WhyNotArrive(there) is { } nobody)
            {
                this.SendText(nobody);
                return;
            }
        }
        else if (!TryPlaceBeside(partner, out x, out y))
        {
            this.SendText(Texts.Marriage.RingNoPlace, view.PartnerName);
            return;
        }

        // nothing refused: the MP goes with the move
        if (sameMap)
        {
            Move(x, y);
        }
        else
        {
            if (!TryTravel(x, y, afterFight: true)) return; // refused by what was asked above: it said why, the MP stays
        }

        Mana -= cost;
        this.SendPointChange(EPoint.SP, -(int)cost);
    }
}
