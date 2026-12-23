using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pallasite.Game.Content;

/// <summary>
/// Reading a file of the realm's content the safe way (docs/design/quests/quests-from-files.md, section 4): only from inside its folder, size and depth
/// limited before it is parsed, strict UTF-8, no control characters, no duplicate names, and nothing is fetched. A fault is added to the report and null
/// is returned; no message holds a piece of the file.
/// </summary>
internal static class ContentFiles
{
    public const int MaxFiles = 200;
    public const int MaxDepth = 24;
    public const int DefaultMaxBytes = 64 * 1024;

    /// <summary>The files of <paramref name="folder"/> with this extension, by name; at most <see cref="MaxFiles"/></summary>
    public static IReadOnlyList<string> List(string folder, string extension, ContentReport report)
    {
        if (!Directory.Exists(folder))
        {
            report.Error(Path.GetFileName(folder), "", ContentCodes.FileUnreadable, "the folder does not exist");
            return [];
        }

        var all = Directory.EnumerateFiles(folder, "*" + extension, SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal).ToList();
        if (all.Count > MaxFiles)
        {
            report.Error(Path.GetFileName(folder), "", ContentCodes.TooManyFiles, $"{all.Count} files: at most {MaxFiles} are read");
            all.RemoveRange(MaxFiles, all.Count - MaxFiles);
        }

        return all;
    }

    /// <summary>Reads <paramref name="path"/>, which must lie inside <paramref name="root"/> (no "..", no link out of it). Null with a fault when it cannot</summary>
    public static byte[]? Read(string root, string path, int maxBytes, ContentReport report)
    {
        var name = Path.GetFileName(path);
        try
        {
            var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(path);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var info = new FileInfo(full);
            if (!full.StartsWith(rootFull, comparison) || !PartsArePlain(rootFull, full))
            {
                report.Error(name, "", ContentCodes.PathOutsideFolder, "the file is not inside the folder of the content");
                return null;
            }

            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.Directory) || info.Attributes.HasFlag(FileAttributes.Device))
            {
                report.Error(name, "", ContentCodes.FileUnreadable, "the file does not exist");
                return null;
            }

            if (info.Length > maxBytes)
            {
                report.Error(name, "", ContentCodes.TooBig, $"the file has {info.Length} bytes, at most {maxBytes}");
                return null;
            }

            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bytes = new byte[Math.Min(info.Length, maxBytes + 1L)];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            report.Error(name, "", ContentCodes.FileUnreadable, "the file cannot be read");
            return null;
        }
    }

    // every part of the path below the root, the file too: a link (a symbolic link, a junction) anywhere in it leads out
    private static bool PartsArePlain(string rootFull, string full)
    {
        var current = rootFull;
        foreach (var part in full[rootFull.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            try
            {
                var attributes = File.GetAttributes(current);
                if (attributes.HasFlag(FileAttributes.ReparsePoint) || new FileInfo(current).LinkTarget is not null) return false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return true; // it does not exist: the caller reports that
            }
        }

        return true;
    }

    /// <summary>Strict UTF-8 (a byte order mark is allowed), and no control character but tab, line feed and carriage return</summary>
    public static string? Decode(string file, byte[] bytes, ContentReport report)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes.AsSpan(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0));
        }
        catch (DecoderFallbackException)
        {
            report.Error(file, "", ContentCodes.InvalidUtf8, "the file is not valid UTF-8");
            return null;
        }

        var line = 1;
        foreach (var c in text)
        {
            if (c == '\n') line++;
            else if (char.IsControl(c) && c is not ('\t' or '\r'))
            {
                report.Error(file, "", ContentCodes.ControlCharacter, $"a control character on line {line}");
                return null;
            }
        }

        return text;
    }

    /// <summary>
    /// Parses the text: depth limited, a name twice in one object is a fault, nothing is fetched ($ref and $schema are plain text). Null with the faults
    /// when it is not good
    /// </summary>
    public static JsonNode? Parse(string file, string text, ContentReport report)
    {
        var before = report.Faults.Count;
        var options = new JsonReaderOptions { MaxDepth = MaxDepth, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), options);
        var frames = new Stack<Frame>();
        try
        {
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        Entered(frames);
                        frames.Push(new Frame(false));
                        break;
                    case JsonTokenType.StartArray:
                        Entered(frames);
                        frames.Push(new Frame(true));
                        break;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        frames.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        var key = reader.GetString()!;
                        var top = frames.Peek();
                        top.Current = key;
                        if (!top.Names!.Add(key))
                            report.Error(file, Pointer(frames), ContentCodes.DuplicateName, "a name is used twice in one object");
                        break;
                    default:
                        Entered(frames);
                        break;
                }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            var depth = e.Message.Contains("maximum configured depth", StringComparison.OrdinalIgnoreCase);
            report.Error(file, "", depth ? ContentCodes.TooDeep : ContentCodes.InvalidJson,
                depth ? $"nested deeper than {MaxDepth}" : $"not valid JSON{(e is JsonException { LineNumber: { } n } ? $", line {n + 1}" : "")}");
            return null;
        }

        if (report.Faults.Count > before) return null;
        try
        {
            var node = JsonNode.Parse(text, null, new JsonDocumentOptions { MaxDepth = MaxDepth, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (HasBadText(node))
            {
                // what an escape can bring that the raw text could not: a control character, a lone surrogate, a mark that turns the text round
                report.Error(file, "", ContentCodes.ControlCharacter, "a text has a control character, a lone surrogate or a mark that changes the direction of the text");
                return null;
            }

            return node;
        }
        catch (JsonException)
        {
            report.Error(file, "", ContentCodes.InvalidJson, "not valid JSON");
            return null;
        }
        catch (InvalidOperationException)
        {
            report.Error(file, "", ContentCodes.ControlCharacter, "a text has a lone surrogate");
            return null;
        }
    }

    private static bool HasBadText(JsonNode? node) => node switch
    {
        JsonValue v => v.TryGetValue<string>(out var text) && ContentText.HasBad(text),
        JsonObject o => o.Any(p => ContentText.HasBad(p.Key) || HasBadText(p.Value)),
        JsonArray a => a.Any(HasBadText),
        _ => false,
    };

    private sealed class Frame(bool array)
    {
        public bool IsArray { get; } = array;
        public HashSet<string>? Names { get; } = array ? null : new(StringComparer.Ordinal);
        public string? Current { get; set; }
        public int Index { get; set; } = -1;
    }

    // a value begins in the frame on top: an array counts it, an object has its name already
    private static void Entered(Stack<Frame> frames)
    {
        if (frames.Count > 0 && frames.Peek() is { IsArray: true } top) top.Index++;
    }

    private static string Pointer(Stack<Frame> frames)
    {
        var sb = new StringBuilder();
        foreach (var f in frames.Reverse())
            sb.Append('/').Append(f.IsArray ? f.Index.ToString(System.Globalization.CultureInfo.InvariantCulture) : (f.Current ?? "").Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal));
        return sb.ToString();
    }
}
