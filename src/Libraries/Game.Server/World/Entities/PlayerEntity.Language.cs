using Pallasite.API.Game.Types;

namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity
{
    /// <summary>
    /// At which level of <paramref name="speaker"/>'s language this player reads him, <see cref="KingdomLanguage.Full"/> for every letter: the own
    /// kingdom, staff and the Language Ring on either side, and everybody with the rule off (<see cref="Extensions.ChatOptions.KingdomLanguages"/>)
    /// </summary>
    internal int Understands(PlayerEntity speaker)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        return !_chat.KingdomLanguages || speaker.IsReadByAll ? KingdomLanguage.Full : Reads(speaker.Empire);
    }

    /// <summary>The speaker's half of <see cref="Understands"/>: every kingdom reads him, whoever listens (staff, the Language Ring)</summary>
    internal bool IsReadByAll => StaffRank > 0 || _specialGains.LanguageRing;

    /// <summary>The listener's half of <see cref="Understands"/>: at which level this player reads <paramref name="kingdom"/></summary>
    internal int Reads(EEmpire kingdom)
    {
        if (kingdom == Empire || kingdom is < EEmpire.SHINSOO or > EEmpire.JINNO || IsReadByAll) return KingdomLanguage.Full;
        return Math.Min((int)(Skills[KingdomLanguage.SkillOf(kingdom)]?.Level ?? 0), KingdomLanguage.Full);
    }
}
