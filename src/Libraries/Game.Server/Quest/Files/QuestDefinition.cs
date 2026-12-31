using Pallasite.Game.Content;
using Pallasite.Game.Quest.Scripts;

namespace Pallasite.Game.Quest.Files;

/// <summary>Monsters that drop an item for the player who is in the step</summary>
internal sealed record DropDef(uint[] Monsters, uint Item, int Percent, int Max, bool Tradeable = false)
{
    /// <summary>The period of the realm's options it falls in, or null: always</summary>
    public string? During { get; init; }
}

/// <param name="Daily">It is done again and again, in rounds: <c>daily</c> or <c>each time</c></param>
internal sealed record StartDef(string[] Npcs, int MinLevel, int MaxLevel, string[] After, bool Daily);

internal sealed record ItemDef(uint Item, byte Count, string[] Classes, string[] Paths)
{
    /// <summary>Whether a player of this class and skill path (<c>none</c>, <c>a</c>, <c>b</c>) gets it; an empty list is everybody</summary>
    public bool IsFor(string @class, string path) => (Classes.Length == 0 || Array.IndexOf(Classes, @class) >= 0) && (Paths.Length == 0 || Array.IndexOf(Paths, path) >= 0);

    /// <summary>The most items one player gets of a list where some are for a class or a path only</summary>
    public static int MostForOne(ItemDef[] items) =>
        ScriptCompiler.ClassNames.Max(c => ScriptCompiler.PathNames.Max(p => items.Count(i => i.IsFor(c, p))));
}

/// <summary>What a payment gives. The numbers are the most of it, which is what the checks look at; where it is drawn (<c>yang 8000 to 20000</c>) the least stands beside them</summary>
internal sealed record RewardDef(uint Yang, uint Experience, ItemDef[] Items, int PercentOfMissing = 0)
{
    /// <summary>The least yang; 0 when it is not drawn</summary>
    public uint YangFrom { get; init; }

    /// <summary>The least of the experience, points or percent as it is written; 0 when it is not drawn</summary>
    public uint ExperienceFrom { get; init; }

    /// <summary><c>experience 10% of level 7</c>: the part of what that level needs, whatever his own level is</summary>
    public int PercentOfLevel { get; init; }

    public int OfLevel { get; init; }
}

/// <summary>A quest file as the checks of a realm and of a folder see it: the script, and what has to be known of it from outside</summary>
internal sealed class QuestDefinition
{
    /// <summary>The end of the name of a quest in JSON, the form before the scripts. No version reads it any more</summary>
    public const string OldSuffix = ".quest.json";

    public required string Id { get; init; }
    public required IReadOnlyDictionary<string, uint> Npcs { get; init; }
    public required StartDef Start { get; init; }

    /// <summary>What runs</summary>
    public required ScriptDefinition Script { get; init; }

    /// <summary>Where it was read from, for the log: <c>quests/shipped/sino_06.quest</c></summary>
    public required string Source { get; init; }

    /// <summary>The first 12 hex characters of the SHA-256 of the file, for the log</summary>
    public required string Hash { get; init; }

    /// <summary>Every text key the script takes from its texts file: they must be there, in both languages</summary>
    public required IReadOnlyCollection<string> TextKeys { get; init; }

    /// <summary>The monsters that any hunt asks for</summary>
    public required HashSet<uint> KillIds { get; init; }

    /// <summary>Where in the file the things are that <see cref="QuestDefinitionChecks"/> names by a pointer</summary>
    public required IReadOnlyDictionary<string, string> Places { get; init; }

    /// <summary>The place of a fault as the author of the file knows it: the line and column</summary>
    public string PlaceOf(string pointer)
    {
        for (var at = pointer; at.Length > 0; at = at[..at.LastIndexOf('/')]) if (Places.TryGetValue(at, out var place)) return place;
        return "";
    }

    /// <summary>Reads a script. A quest in JSON is a fault that says where to read how it is written now: left alone, it would only go missing</summary>
    public static QuestDefinition? Read(string file, byte[] bytes, ContentReport report)
    {
        if (!IsOld(file)) return ScriptCompiler.Read(file, bytes, report);
        report.Error(file, "", "old_quest_file", file.StartsWith("quests/shipped/", StringComparison.Ordinal)
            ? "a quest in JSON is no longer read. The server ships none, so this file is left over from an older version: take it away."
            : "a quest in JSON is no longer read. Write it as a script (docs/guide/guides/writing-quests.md, 'From a quest in JSON', says how, and players keep what they saved), then take this file away.");
        return null;
    }

    private static bool IsOld(string name) => name.EndsWith(OldSuffix, StringComparison.Ordinal);

    /// <summary>Whether a file of the quests' folder is a quest, not a texts file</summary>
    public static bool IsQuest(string name) => name.EndsWith(ScriptCompiler.Suffix, StringComparison.Ordinal) || IsOld(name);
}
