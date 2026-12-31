using System.Globalization;

namespace Pallasite.API;

/// <summary>
/// How the numbers of a <see cref="Text"/> are written for a player: a whole number of 1000 or more has the separator of his language (600.000 in
/// Portuguese, 600,000 in English), whatever the template says; a number with a format of its own (<c>{0:F1}</c>), a decimal and everything else are
/// written as before. The one place of it: every <c>Text.Format</c> and <c>Text.Line</c> goes through here.
/// </summary>
public sealed class TextFormat : IFormatProvider, ICustomFormatter
{
    private static readonly NumberFormatInfo PtNumbers = Numbers(".");
    private static readonly NumberFormatInfo EnNumbers = Numbers(",");

    private readonly NumberFormatInfo _numbers;

    private TextFormat(NumberFormatInfo numbers) => _numbers = numbers;

    public static TextFormat Pt { get; } = new(PtNumbers);

    public static TextFormat En { get; } = new(EnNumbers);

    public static TextFormat For(Language language) => language == Language.En ? En : Pt;

    private static NumberFormatInfo Numbers(string group)
    {
        var info = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        info.NumberGroupSeparator = group;
        info.NumberGroupSizes = [3];
        return info;
    }

    // what is counted in the texts of the server, in both languages: every one of them takes an 's' for many
    private const string Counted = "segundo|minuto|hora|dia|metro|unidade|sítio|abate|monstro|ponto|coisa|second|minute|hour|day|metre|unit|place|kill|point|thing";

    private static readonly System.Text.RegularExpressions.Regex OneOfThem = Pattern($@"(?:\b(?<verb>[Ff]alta|[Rr]esta)m (?<about>cerca de )?)?(?<![\d.,])1 (?<what>{Counted})(?:s\b|\(s\))(?<are> are left)?");

    private static readonly System.Text.RegularExpressions.Regex Many = Pattern($@"(?<=\d )(?<what>{Counted})\(s\)");

    private static System.Text.RegularExpressions.Regex Pattern(string pattern) =>
        new(pattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// A count of exactly 1 is written in the singular, in either language ("falta 1 segundo", "1 second is left"), and what a text writes as <c>dia(s)</c>
    /// becomes the one or the many: the one place of it, so no text needs its own wording for the one. Anything that is not a number followed by one of
    /// these words is left as it is
    /// </summary>
    public static string Singular(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Contains("1 ", StringComparison.Ordinal))
            text = OneOfThem.Replace(text, m => $"{(m.Groups["verb"] is { Success: true } verb ? $"{verb.Value} {m.Groups["about"].Value}" : "")}1 {m.Groups["what"].Value}{(m.Groups["are"].Success ? " is left" : "")}");
        return text.Contains("(s)", StringComparison.Ordinal) ? Many.Replace(text, "${what}s") : text;
    }

    public object? GetFormat(Type? formatType) =>
        formatType == typeof(ICustomFormatter) ? this : formatType == typeof(NumberFormatInfo) ? _numbers : CultureInfo.InvariantCulture.GetFormat(formatType);

    public string Format(string? format, object? arg, IFormatProvider? formatProvider)
    {
        if (string.IsNullOrEmpty(format) && IsWhole(arg, out var value) && (value >= 1000 || value <= -1000))
        {
            return value.ToString("N0", _numbers);
        }

        return arg is IFormattable formattable ? formattable.ToString(format, CultureInfo.InvariantCulture) : arg?.ToString() ?? "";
    }

    private static bool IsWhole(object? arg, out decimal value)
    {
        switch (arg)
        {
            case int i: value = i; return true;
            case uint u: value = u; return true;
            case long l: value = l; return true;
            case ulong ul: value = ul; return true;
            case short s: value = s; return true;
            case ushort us: value = us; return true;
            default: value = 0; return false;
        }
    }
}
