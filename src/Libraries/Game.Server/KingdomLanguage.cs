using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.Game;

/// <summary>
/// The kingdoms' languages (docs/design/kingdom-languages.md): what a line of one kingdom reads as to somebody of another. Pure: the same
/// line, kingdom and share give the same result
/// </summary>
internal static class KingdomLanguage
{
    /// <summary>The level of a language skill that reads every letter (M1)</summary>
    public const int Full = 20;

    // our own tables, one for each kingdom (Shinsoo, Chunjo, Jinno): what each letter from a to z is read as; no letter stays itself
    internal static readonly string[] Tables =
    [
        "omtgirkvubndslafzpchexjqwy",
        "urmvaktpowdsbgelxnhfizqycj",
        "ikzmupnseqgtvrabwldcofyjhx",
    ];

    /// <summary>The skill that teaches the language of <paramref name="kingdom"/></summary>
    public static ESkill SkillOf(EEmpire kingdom) => (ESkill)((int)ESkill.LANGUAGE_SHINSOO - (int)EEmpire.SHINSOO + (int)kingdom);

    /// <summary>The percent of the letters that stay readable at <paramref name="level"/> of the skill: 10, 20 at 1, even steps to 90 at 19, all at M1</summary>
    public static int ReadableShare(int level) => level <= 0 ? 10 : level >= Full ? 100 : 20 + (level - 1) * 70 / 18;

    /// <summary>
    /// <paramref name="line"/> from <paramref name="from"/> on, as read with <paramref name="share"/> percent of its letters known. Only letters
    /// change, one character for one, the capital kept; an accented letter is its base letter for the table. The codes of colours and links stay
    /// </summary>
    public static string Scramble(string line, int from, EEmpire kingdom, int share)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (share >= 100 || kingdom is < EEmpire.SHINSOO or > EEmpire.JINNO) return line;

        var table = Tables[(int)kingdom - (int)EEmpire.SHINSOO];
        var chars = line.ToCharArray();
        var letter = 0;
        for (var i = from; i < chars.Length; i++)
        {
            var c = chars[i];
            if (c == '|')
            {
                i += CodeLength(line.AsSpan(i)) - 1;
                continue;
            }

            var plain = PlainLetter(c);
            // 37 and 100 share no factor: of every 100 letters in a row exactly <share> are known, spread over the line
            if (plain == '\0' || letter++ * 37 % 100 < share) continue;
            var read = table[plain - 'a'];
            chars[i] = char.IsUpper(c) ? char.ToUpperInvariant(read) : read;
        }

        return new string(chars);
    }

    /// <summary>How many characters the code that starts here has; 1 (the sign alone) when it is none, so what follows is text</summary>
    private static int CodeLength(ReadOnlySpan<char> at)
    {
        if (at.Length < 2) return 1;
        switch (at[1])
        {
            case '|' or 'r' or 'h':
                return 2;
            case 'c':
                return at.Length >= 10 && IsHex(at[2..10]) ? 10 : 1;
            case 'H':
                // a link's data only as the client writes it (a word, then numbers): anything else would carry clear text past the table
                var end = at.IndexOf("|h", StringComparison.Ordinal);
                if (end < 0) return 1;
                var data = at[2..end];
                var colon = data.IndexOf(':');
                if (colon is < 1 or > 16) return 1;
                foreach (var c in data[..colon]) if (!char.IsAsciiLetter(c)) return 1;
                foreach (var c in data[colon..]) if (!char.IsAsciiHexDigit(c) && c is not (':' or '-')) return 1;
                return end + 2;
            default:
                return 1;
        }

        static bool IsHex(ReadOnlySpan<char> text)
        {
            foreach (var c in text) if (!char.IsAsciiHexDigit(c)) return false;
            return true;
        }
    }

    /// <summary>The letter from a to z that <paramref name="c"/> is or carries an accent of; '\0' when it is no letter</summary>
    private static char PlainLetter(char c)
    {
        var lower = char.ToLowerInvariant(c);
        return lower switch
        {
            >= 'a' and <= 'z' => lower,
            >= '\u00E0' and <= '\u00E6' => 'a',
            '\u00E7' => 'c',
            >= '\u00E8' and <= '\u00EB' => 'e',
            >= '\u00EC' and <= '\u00EF' => 'i',
            '\u00F0' => 'd',
            '\u00F1' => 'n',
            >= '\u00F2' and <= '\u00F6' or '\u00F8' or '\u0153' => 'o',
            >= '\u00F9' and <= '\u00FC' => 'u',
            '\u00FD' or '\u00FF' => 'y',
            '\u00DF' or '\u0161' => 's',
            '\u00FE' => 't',
            '\u017E' => 'z',
            '\u0192' => 'f',
            _ => '\0',
        };
    }
}
