using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Marriages;

namespace Pallasite.Game.World.Entities;

// The lovers' items and the love points (docs/design/marriage.md, parts M5 and M6)
public partial class PlayerEntity
{
    /// <summary>What the lovers' items give him, as of the last second: a hit reads it and works nothing out</summary>
    internal LoverBonus Lovers { get; private set; }

    /// <summary>He gained monster experience: the love points of the pair grow when the partner is on the same map</summary>
    internal void FoughtBesideThePartner(int experience, int level)
    {
        if (Marriage is not null) Services.GetRequiredService<MarriageService>().Fought(this, experience, level);
    }

    /// <summary>Every second, on the tick: the equipment, the pair, the partner's map and the love points may each have changed</summary>
    internal void RefreshLovers() => Lovers = Marriage is null ? default : Services.GetRequiredService<MarriageService>().BonusOf(this);
}
