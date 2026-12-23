using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pallasite.Game.Content;

/// <summary>
/// What a file may say, taken from the one source there is: the records the loader reads. A name that is not a parameter of the record is an
/// <see cref="ContentCodes.UnknownField"/> error, so the loader and the check cannot disagree.
/// </summary>
internal static class ContentShape
{
    /// <summary>The names of a record's members as the file spells them (the parameters of its biggest constructor, in camel case)</summary>
    public static IReadOnlyList<ParameterInfo> Members(Type type) =>
        type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault()?.GetParameters() ?? [];

    private static string Name(ParameterInfo p) => JsonNamingPolicy.CamelCase.ConvertName(p.Name!);

    /// <summary>For a list or an array its element, for a nullable its type, else the type</summary>
    public static Type Inner(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsArray) return type.GetElementType()!;
        if (type.IsGenericType && type.GetGenericArguments() is [var one] && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)) return one;
        return type;
    }

    private static bool IsList(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type != typeof(string) && (type.IsArray || (type.IsGenericType && type.GetGenericArguments().Length == 1 && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)));
    }

    /// <summary>A record whose members are read by name (not text, number, a raw JSON element or an enum)</summary>
    private static bool IsRecord(Type type) =>
        type.IsClass && type != typeof(string) && type != typeof(JsonElement) && type.GetMethod("<Clone>$") is not null;

    /// <summary>Reports the unknown members (and drops them, so the loader sees none), at every depth</summary>
    public static void Strip(JsonNode? node, Type type, string file, ContentReport report, string pointer = "")
    {
        var inner = Inner(type);
        if (IsList(type))
        {
            if (node is not JsonArray array) return;
            for (var i = 0; i < array.Count; i++) Strip(array[i], inner, file, report, $"{pointer}/{i}");
            return;
        }

        if (node is not JsonObject obj || !IsRecord(inner)) return;
        var members = Members(inner).ToDictionary(Name, p => p.ParameterType, StringComparer.Ordinal);
        foreach (var key in obj.Select(p => p.Key).ToList())
        {
            if (!members.TryGetValue(key, out var memberType))
            {
                report.Error(file, $"{pointer}/{Escape(key)}", ContentCodes.UnknownField, $"the field {(key.Length > 40 ? key[..40] : key)} is not known here");
                obj.Remove(key);
            }
            else
            {
                Strip(obj[key], memberType, file, report, $"{pointer}/{Escape(key)}");
            }
        }
    }

    private static string Escape(string key) => key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
}
