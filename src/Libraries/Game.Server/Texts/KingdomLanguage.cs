using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.Game;

/// <summary>
/// The kingdoms' languages (docs/design/social/kingdom-languages.md): what a line of one kingdom reads as to somebody of another. Pure: the same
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
    /// change, one character for one, the capital kept; an accented letter is its base letter for the table, and every other letter one the table
    /// has too. An item's link and the colour before it stay
    /// </summary>
    public static string Scramble(string line, int from, EEmpire kingdom, int share)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (share >= 100 || kingdom is < EEmpire.SHINSOO or > EEmpire.JINNO) return line;

        return string.Create(line.Length, (Line: line, From: from, Table: Tables[(int)kingdom - (int)EEmpire.SHINSOO], Share: share), static (chars, s) =>
        {
            s.Line.CopyTo(chars);
            var letter = 0;
            for (var i = s.From; i < chars.Length; i++)
            {
                var c = chars[i];
                if (c == '|')
                {
                    i += CodeLength(s.Line.AsSpan(i)) - 1;
                    continue;
                }

                var plain = PlainLetter(c);
                // 37 and 100 share no factor: of every 100 letters in a row exactly <share> are known, spread over the line
                if (plain == '\0' || letter++ * 37 % 100 < s.Share) continue;
                var read = s.Table[plain - 'a'];
                chars[i] = char.IsUpper(c) ? char.ToUpperInvariant(read) : read;
            }
        });
    }

    /// <summary>How many characters the code that starts here has; 1 (the sign alone) when it is none, so what follows is text</summary>
    private static int CodeLength(ReadOnlySpan<char> at)
    {
        if (at.Length < 2) return 1;
        return at[1] switch
        {
            '|' or 'r' or 'h' => 2,
            // eight hex digits can spell words: a colour code stays only before the link it colours
            'c' => at.Length >= 10 && IsHex(at[2..10]) && LinkLength(at[10..]) > 0 ? 10 : 1,
            'H' => Math.Max(1, LinkLength(at)),
            _ => 1,
        };
    }

    /// <summary>
    /// The length of an item's link up to the end of its data, 0 when what starts here is none: <c>|Hitem:</c>, five numbers in hex (the item, its
    /// flags, three sockets), then up to seven pairs of a bonus and its value (which may be negative), then <c>|h</c>. Anything else could carry
    /// clear text past the table
    /// </summary>
    internal static int LinkLength(ReadOnlySpan<char> at)
    {
        const string start = "|Hitem:";
        const int numbers = 5, mostPairs = 7;
        if (!at.StartsWith(start, StringComparison.Ordinal)) return 0;
        var end = at.IndexOf("|h", StringComparison.Ordinal);
        if (end < 0) return 0;

        var data = at[start.Length..end];
        var count = 0;
        foreach (var range in data.Split(':'))
        {
            var number = data[range];
            var value = count >= numbers && (count - numbers) % 2 == 1;
            var bonus = count >= numbers && !value; // one byte in the item: two digits at most
            if (value && number.Length > 1 && number[0] == '-') number = number[1..];
            if (number.Length > (bonus ? 2 : 8) || !IsHex(number) || ++count > numbers + 2 * mostPairs) return 0;
        }

        return count >= numbers && (count - numbers) % 2 == 0 ? end + 2 : 0;
    }

    private static bool IsHex(ReadOnlySpan<char> text)
    {
        foreach (var c in text) if (!char.IsAsciiHexDigit(c)) return false;
        return !text.IsEmpty;
    }

    /// <summary>
    /// The letter from a to z that <paramref name="c"/> is or carries an accent of; any other letter takes one by the number of its character;
    /// '\0' when it is no letter
    /// </summary>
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
            _ => char.IsLetter(c) ? (char)('a' + lower % 26) : '\0',
        };
    }
}
