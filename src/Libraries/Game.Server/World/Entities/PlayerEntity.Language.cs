namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity
{
    /// <summary>
    /// At which level of <paramref name="speaker"/>'s language this player reads him, <see cref="KingdomLanguage.Full"/> for every letter: the own
    /// kingdom, staff and the Language Ring on either side, and everybody with the rule off (<see cref="Extensions.ChatOptions.KingdomLanguages"/>)
    /// </summary>
    internal int Understands(PlayerEntity speaker)
    {
        if (!_chat.KingdomLanguages || speaker.Empire == Empire || StaffRank > 0 || speaker.StaffRank > 0 ||
            _specialGains.LanguageRing || speaker._specialGains.LanguageRing) return KingdomLanguage.Full;

        return Math.Min((int)(Skills[KingdomLanguage.SkillOf(speaker.Empire)]?.Level ?? 0), KingdomLanguage.Full);
    }
}
