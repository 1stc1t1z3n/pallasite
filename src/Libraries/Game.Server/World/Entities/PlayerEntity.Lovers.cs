using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Marriages;

namespace Pallasite.Game.World.Entities;

// The lovers' items and the love points (docs/design/marriage.md, parts M5 and M6)
public partial class PlayerEntity
{
    /// <summary>What the lovers' items give him, as of the last second: a hit reads it and works nothing out</summary>
    internal LoverBonus Lovers { get; private set; }

    private TimeSpan _monsterFightAt = Never;

    /// <summary>He dealt a hit to a monster, or took one from a monster, now. Kept only for one with a pair: a hit of anybody else reads no clock</summary>
    internal void NoteMonsterFight()
    {
        if (Marriage is not null) _monsterFightAt = HitClock;
    }

    /// <summary>Whether he dealt or took a monster's hit in these last seconds (0: not asked, always true)</summary>
    internal bool FoughtMonsterWithin(int seconds) => seconds <= 0 || HitClock - _monsterFightAt <= TimeSpan.FromSeconds(seconds);

    /// <summary>He gained monster experience: the love points of the pair grow when the partner is there</summary>
    internal void FoughtBesideThePartner(int experience, int level)
    {
        if (Marriage is not null) Services.GetRequiredService<MarriageService>().Fought(this, experience, level);
    }

    /// <summary>His equipment changed: what the lovers' items give to the two stops or starts now, not at the next second</summary>
    private void RefreshLoversOfThePair()
    {
        if (Marriage is null) return;
        RefreshLovers();
        Services.GetRequiredService<MarriageService>().OnlinePartnerOf(this)?.RefreshLovers();
    }

    /// <summary>Every second, on the tick: the equipment, the pair, where the partner is and the love points may each have changed</summary>
    internal void RefreshLovers() => Lovers = Marriage is null ? default : Services.GetRequiredService<MarriageService>().BonusOf(this);
}
