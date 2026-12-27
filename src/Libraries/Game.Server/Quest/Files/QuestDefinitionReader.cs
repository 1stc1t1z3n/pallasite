using Pallasite.Game.Content;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pallasite.Game.Quest.Files;

/// <summary>
/// Reads <c>&lt;id&gt;.quest.json</c> (docs/design/quests/quests-from-files.md). Every fault is collected, none stops the reading: a person or the quest
/// script gets all of them at once. A definition comes back only without an error. An unknown field is an error (a typo must not pass).
/// </summary>
internal static partial class QuestDefinitionReader
{
    public const int MaxBytes = 64 * 1024, MaxSteps = 12, MaxInnerSteps = 6, MaxDepth = 16, MaxDrops = 4;

    [GeneratedRegex("^[a-z0-9_]{1,24}$", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex("^[a-z0-9_.]{1,48}$", RegexOptions.CultureInvariant)]
    private static partial Regex Key();

    [GeneratedRegex(@"^[a-z0-9_]{1,32}(\{empire\})?$")]
    private static partial Regex ServerFlagName();

    // an id that begins with _ belongs to the server (the duels keep a player's block in the row _duel_block): a file never takes one
    [GeneratedRegex("^[a-z0-9][a-z0-9_]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex QuestId();

    /// <summary>The words no step, flag or name may be: the saved states <c>done</c> and <c>rest</c>, the paid mark of the quest, and what begins with <c>paid_</c></summary>
    private static bool Reserved(string word) => word is "done" or "rest" or "quest" or "kind" or "day" || word.StartsWith("paid_", StringComparison.Ordinal);

    /// <param name="file">The name shown in a fault: <c>quests/shipped/sino_06.quest.json</c></param>
    /// <param name="bytes">The file as it is</param>
    /// <param name="report">Where the faults go: the shared report of the content checks</param>
    public static QuestDefinition? Read(string file, byte[] bytes, ContentReport report)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(report);
        var before = report.Faults.Count(f => f.Severity == ContentFault.Error);
        if (bytes.Length > MaxBytes)
        {
            report.Error(file, "", ContentCodes.TooBig, $"The file has {bytes.Length} bytes; at most {MaxBytes} are read.");
            return null;
        }

        // the shared reading: strict UTF-8, no control characters, a depth limit, a name twice in one object is a fault; then the fields
        if (ContentFiles.Decode(file, bytes, report) is not { } text || ContentFiles.Parse(file, text, report) is null) return null;
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxDepth, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            report.Error(file, "", ContentCodes.TooDeep, $"The file goes deeper than {MaxDepth} levels.");
            return null;
        }

        using var _ = doc;
        var read = new Run(file, report);
        var definition = read.Quest(doc.RootElement, Path.GetFileName(file));
        definition = definition is null ? null : Seal(definition, bytes);
        return report.Faults.Count(f => f.Severity == ContentFault.Error) > before ? null : definition;
    }

    /// <summary>A quest file of either kind, by its name: a script (<c>.quest</c>) or a JSON definition (<c>.quest.json</c>)</summary>
    public static QuestDefinition? ReadAny(string file, byte[] bytes, ContentReport report) =>
        file.EndsWith(Scripts.ScriptCompiler.Suffix, StringComparison.Ordinal) ? Scripts.ScriptCompiler.Read(file, bytes, report) : Read(file, bytes, report);

    /// <summary>Whether a file of the quests' folder is a quest, not a texts file</summary>
    public static bool IsQuest(string name) => name.EndsWith(QuestManager.DefinitionSuffix, StringComparison.Ordinal) || name.EndsWith(Scripts.ScriptCompiler.Suffix, StringComparison.Ordinal);

    private static QuestDefinition Seal(QuestDefinition d, byte[] bytes)
    {
        var hash = Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();
        return d.Hash.Length == 0 ? d.With(hash) : d;
    }

    private static QuestDefinition With(this QuestDefinition d, string hash) => new()
    {
        Id = d.Id, Enabled = d.Enabled, Npcs = d.Npcs, Start = d.Start, Steps = d.Steps, Reward = d.Reward, Source = d.Source, Hash = hash,
        TextKeys = d.TextKeys, KillIds = d.KillIds,
    };

    private sealed class Run(string file, ContentReport report)
    {
        private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
        private readonly HashSet<string> _words = new(StringComparer.Ordinal); // one namespace: steps, flags and NPC names
        private Dictionary<string, uint> _npcs = [];

        private void Error(string pointer, string code, string message) => report.Error(file, pointer, code, message);

        /// <summary>The fields of an object, each read once; <see cref="End"/> turns the ones nobody read into faults</summary>
        private sealed class Obj(Run run, JsonElement element, string pointer)
        {
            private readonly HashSet<string> _read = new(StringComparer.Ordinal);
            public string Pointer => pointer;

            public bool Has(string name) => element.TryGetProperty(name, out _);

            private bool Take(string name, JsonValueKind kind, out JsonElement value)
            {
                _read.Add(name);
                if (!element.TryGetProperty(name, out value)) return false;
                if (value.ValueKind == kind) return true;
                run.Error($"{pointer}/{name}", "bad_value", $"'{name}' must be a {kind.ToString().ToLowerInvariant()}.");
                return false;
            }

            public string? Str(string name, bool required = false)
            {
                if (Take(name, JsonValueKind.String, out var v)) return v.GetString();
                if (required && !element.TryGetProperty(name, out _)) run.Error(pointer, "missing_field", $"'{name}' is needed.");
                return null;
            }

            public int? Int(string name, int min, int max, bool required = false)
            {
                if (Take(name, JsonValueKind.Number, out var v))
                {
                    if (v.TryGetInt32(out var n) && n >= min && n <= max) return n;
                    run.Error($"{pointer}/{name}", "over_limit", $"'{name}' must be a whole number from {min} to {max}; found {v.GetRawText()}.");
                    return null;
                }

                if (required && !element.TryGetProperty(name, out _)) run.Error(pointer, "missing_field", $"'{name}' is needed.");
                return null;
            }

            /// <summary>A text key or a list of text keys (the lines are said one after the other)</summary>
            public string[] Keys(string name)
            {
                _read.Add(name);
                if (!element.TryGetProperty(name, out var v)) return [];
                if (v.ValueKind == JsonValueKind.String) return [v.GetString() ?? ""];
                if (v.ValueKind == JsonValueKind.Array && v.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String)) return [.. v.EnumerateArray().Select(x => x.GetString() ?? "")];
                run.Error($"{pointer}/{name}", "bad_value", $"'{name}' is a text key or a list of text keys.");
                return [];
            }

            public bool Flag(string name, bool fallback)
            {
                _read.Add(name);
                if (!element.TryGetProperty(name, out var v)) return fallback;
                if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) return v.GetBoolean();
                run.Error($"{pointer}/{name}", "bad_value", $"'{name}' must be true or false.");
                return fallback;
            }

            public Obj? Object(string name, bool required = false)
            {
                if (Take(name, JsonValueKind.Object, out var v)) return new Obj(run, v, $"{pointer}/{name}");
                if (required && !element.TryGetProperty(name, out _)) run.Error(pointer, "missing_field", $"'{name}' is needed.");
                return null;
            }

            public JsonElement? Array(string name, bool required = false)
            {
                if (Take(name, JsonValueKind.Array, out var v)) return v;
                if (required && !element.TryGetProperty(name, out _)) run.Error(pointer, "missing_field", $"'{name}' is needed.");
                return null;
            }

            public IEnumerable<(string Name, JsonElement Value)> All()
            {
                foreach (var p in element.EnumerateObject()) yield return (p.Name, p.Value);
            }

            public void End()
            {
                foreach (var p in element.EnumerateObject())
                {
                    if (!_read.Contains(p.Name)) run.Error($"{pointer}/{p.Name}", "unknown_field", $"'{p.Name}' is not a field of this object.");
                }
            }
        }

        public QuestDefinition? Quest(JsonElement root, string fileName)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                Error("", "bad_value", "The file must be a JSON object.");
                return null;
            }

            var o = new Obj(this, root, "");
            if (o.Int("format", 1, 1, true) is null) { /* reported */ }
            var id = o.Str("id", true);
            if (id is not null && (!QuestId().IsMatch(id) || Pallasite.API.Core.Models.QuestState.IsServerOwn(id))) Error("/id", "bad_value", "The id is lower case letters, digits and _, up to 32, and does not begin with _ (those belong to the server).");
            if (id == QuestTexts.Realm) Error("/id", "bad_value", "'realm' is the texts file of the whole realm, not a quest.");
            var expected = fileName.EndsWith(".quest.json", StringComparison.Ordinal) ? fileName[..^".quest.json".Length] : fileName;
            if (id is not null && id != expected) Error("/id", "bad_value", $"The id '{id}' must be the name of the file ('{expected}').");
            var enabled = o.Flag("enabled", true);

            if (o.Object("npcs", true) is { } npcs)
            {
                foreach (var (name, value) in npcs.All())
                {
                    if (!Word().IsMatch(name) || Reserved(name)) Error($"/npcs/{name}", "bad_value", $"'{name}' is not a usable name.");
                    else if (!_words.Add(name)) Error($"/npcs/{name}", "duplicate_id", $"The name '{name}' is used twice in the file.");
                    if (value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out var vnum) && vnum > 0) _npcs[name] = vnum;
                    else Error($"/npcs/{name}", "bad_value", "An NPC is its number in the monsters' table.");
                }
            }

            var start = Start(o.Object("start", true));
            var steps = new List<StepDef>();
            if (o.Array("steps", true) is { } list)
            {
                if (list.GetArrayLength() is 0 or > MaxSteps) Error("/steps", "over_limit", $"A quest has 1 to {MaxSteps} steps; found {list.GetArrayLength()}.");
                var i = 0;
                foreach (var item in list.EnumerateArray())
                {
                    if (i < MaxSteps && Step(item, $"/steps/{i}", top: true) is { } step) steps.Add(step);
                    i++;
                }
            }

            var reward = Reward(o.Object("reward"));
            o.End();
            if (steps.Count > 0 && steps[^1] is { } lastStep && (lastStep.Gives.Length > 0 || lastStep.Pages.Length > 0)) Error("/steps", "bad_value", "The last step has no 'gives' or 'pages': the reward of the quest says and gives those.");
            if (id is null || start is null || (steps.Count == 0)) return null;
            if (steps[^1].Auto) Error($"/steps/{steps.Count - 1}/auto", "bad_value", "The last step is turned in to its NPC for the reward: it cannot be 'auto'.");

            var kill = new HashSet<uint>();
            foreach (var step in steps) foreach (var part in step.Parts) foreach (var m in part.Monsters) kill.Add(m);
            return new QuestDefinition
            {
                Id = id, Enabled = enabled, Npcs = _npcs, Start = start, Steps = [.. steps], Reward = reward, Source = file, TextKeys = _keys, KillIds = kill,
            };
        }

        private string? TextKey(string? key, string pointer)
        {
            if (key is null) return null;
            var plain = key.EndsWith(MapKey.Suffix, StringComparison.Ordinal) ? key[..^MapKey.Suffix.Length] : key; // "x.{map}": a text of each map beside the one for the rest
            if (!Key().IsMatch(plain)) Error(pointer, "bad_value", $"'{key}' is not a text key (lower case letters, digits, _ and .).");
            else _keys.Add(plain);
            return key;
        }

        private string? NpcName(string? name, string pointer)
        {
            if (name is not null && !_npcs.ContainsKey(name)) Error(pointer, "unknown_name", $"'{name}' is not in 'npcs'.");
            return name;
        }

        private string[][] Pages(Obj o, string name)
        {
            var pages = new List<string[]>();
            if (o.Array(name) is not { } list) return [];
            var i = 0;
            foreach (var page in list.EnumerateArray())
            {
                var lines = new List<string>();
                if (page.ValueKind == JsonValueKind.String) lines.Add(page.GetString() ?? "");
                else if (page.ValueKind == JsonValueKind.Array)
                {
                    foreach (var line in page.EnumerateArray())
                    {
                        if (line.ValueKind == JsonValueKind.String) lines.Add(line.GetString() ?? "");
                        else Error($"{o.Pointer}/{name}/{i}", "bad_value", "A page holds text keys.");
                    }
                }
                else Error($"{o.Pointer}/{name}/{i}", "bad_value", "A page is a text key or a list of text keys.");

                if (lines.Count is 0 or > 6) Error($"{o.Pointer}/{name}/{i}", "over_limit", $"A page has 1 to 6 lines; found {lines.Count}.");
                foreach (var line in lines) TextKey(line, $"{o.Pointer}/{name}/{i}");
                pages.Add([.. lines]);
                i++;
            }

            return [.. pages];
        }

        private StartDef? Start(Obj? o)
        {
            if (o is null) return null;
            var npcs = new List<string>();
            if (o.Str("npc") is { } one) npcs.Add(NpcName(one, $"{o.Pointer}/npc")!);
            else Error(o.Pointer, "missing_field", "'npc' is needed.");
            string? tooLow = null;
            int min = 0, max = 0;
            if (o.Object("level") is { } level)
            {
                min = level.Int("min", 1, 255) ?? 0;
                max = level.Int("max", 1, 255) ?? 0;
                tooLow = TextKey(level.Str("tooLow"), $"{level.Pointer}/tooLow");
                level.End();
            }

            var after = new List<string>();
            if (o.Array("after") is { } list)
            {
                foreach (var q in list.EnumerateArray())
                {
                    if (q.ValueKind == JsonValueKind.String && QuestId().IsMatch(q.GetString() ?? "")) after.Add(q.GetString()!);
                    else Error($"{o.Pointer}/after", "bad_value", "'after' holds quest ids.");
                }
            }

            var daily = false;
            if (o.Str("repeat") is { } repeat)
            {
                daily = repeat == "daily";
                if (!daily && repeat != "once") Error($"{o.Pointer}/repeat", "bad_value", "'repeat' is \"once\" or \"daily\".");
            }

            var rest = TextKey(o.Str("rest"), $"{o.Pointer}/rest");
            if (daily && rest is null) Error(o.Pointer, "missing_field", "A daily quest needs 'rest': what the NPC says when the round of the day is done.");
            if (!daily && rest is not null) Error($"{o.Pointer}/rest", "unknown_field", "'rest' is for a daily quest.");
            var pages = Pages(o, "pages");
            var started = new List<(string, int)>();
            if (o.Object("flags") is { } flags)
            {
                foreach (var (name, value) in flags.All())
                {
                    if (!Word().IsMatch(name) || Reserved(name)) Error($"{flags.Pointer}/{name}", "bad_value", $"'{name}' is not a usable flag name.");
                    else if (!_words.Add(name)) Error($"{flags.Pointer}/{name}", "duplicate_id", $"The name '{name}' is used twice in the file.");
                    else if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var n) || n is < 0 or > 1000) Error($"{flags.Pointer}/{name}", "over_limit", "A flag set at the start is a whole number from 0 to 1000.");
                    else started.Add((name, n));
                }

                if (started.Count > 4) Error(flags.Pointer, "over_limit", "A quest sets at most 4 flags at its start.");
            }

            AskDef? ask = null;
            if (o.Flag("ask", true))
            {
                ask = new AskDef(TextKey(o.Str("accept"), $"{o.Pointer}/accept"), TextKey(o.Str("notNow"), $"{o.Pointer}/notNow"), TextKey(o.Str("declined"), $"{o.Pointer}/declined"));
            }
            else if (o.Has("accept") || o.Has("notNow") || o.Has("declined")) Error(o.Pointer, "unknown_field", "'accept', 'notNow' and 'declined' are for a quest that asks (not 'ask': false).");

            o.End();
            return new StartDef([.. npcs], min, max, tooLow, [.. after], pages, daily, rest, [.. started], ask);
        }

        private StepDef? Step(JsonElement element, string pointer, bool top)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                Error(pointer, "bad_value", "A step is an object.");
                return null;
            }

            var o = new Obj(this, element, pointer);
            var id = o.Str("id", true);
            if (id is not null)
            {
                if (!Word().IsMatch(id) || Reserved(id)) Error($"{pointer}/id", "bad_value", $"'{id}' is not a usable step id (lower case letters, digits and _, up to 24; not done, rest, quest or paid_...).");
                else if (!_words.Add(id)) Error($"{pointer}/id", "duplicate_id", $"The name '{id}' is used twice in the file.");
            }

            var kindName = o.Str("kind", true);
            var flag = id;
            if (o.Str("flag") is { } named)
            {
                if (!Word().IsMatch(named) || Reserved(named)) Error($"{pointer}/flag", "bad_value", $"'{named}' is not a usable flag name.");
                else if (_words.Add(named)) flag = named;
                else Error($"{pointer}/flag", "duplicate_id", $"The name '{named}' is used twice in the file.");
            }

            var shows = Shows(o.Object("shows"));
            var turnIn = o.Object("turnIn");
            string? npc = null, back = null;
            if (turnIn is not null)
            {
                npc = NpcName(turnIn.Str("npc", true), $"{turnIn.Pointer}/npc");
                back = TextKey(turnIn.Str("text", kindName is not ("deliver" or "talk")), $"{turnIn.Pointer}/text"); // the line of the panel when the step is done: go back to him
                turnIn.End();
            }

            // a running quest always has a step to show and a person to go to: every step that counts something has its line, and every step its way back
            if (!string.Equals(kindName, "all", StringComparison.Ordinal) && shows is null) Error(pointer, "missing_field", "A step needs 'shows': the line of the quest panel while it runs.");

            if (top && turnIn is null) Error(pointer, "missing_field", "A top-level step needs 'turnIn'.");
            if (!top && turnIn is not null) Error($"{pointer}/turnIn", "unknown_field", "Only a top-level step has 'turnIn'.");
            var where = o.Keys("where").Select(k => TextKey(k, $"{pointer}/where")!).ToArray();
            if (where.Length > 6) Error($"{pointer}/where", "over_limit", $"'where' has 1 to 6 lines; found {where.Length}.");
            var gives = top ? ItemDefs(o, "gives").ToArray() : [];
            var stepPages = top ? Pages(o, "pages") : [];
            var stepFull = top ? TextKey(o.Str("full"), $"{pointer}/full") : null;
            var stepBusy = top ? TextKey(o.Str("busy"), $"{pointer}/busy") : null;
            if (gives.Length > 0 && (stepFull is null || stepBusy is null)) Error(pointer, "missing_field", "A step that gives items needs 'full' and 'busy'.");
            var left = TextKey(o.Str("left"), $"{pointer}/left");
            var missing = TextKey(o.Str("missing"), $"{pointer}/missing");
            var auto = o.Flag("auto", false);
            var tell = TextKey(o.Str("tell"), $"{pointer}/tell");
            var lost = TextKey(o.Str("lost"), $"{pointer}/lost");
            if (auto && !top) Error($"{pointer}/auto", "bad_value", "'auto' is for a top-level step.");

            StepDef? result = null;
            var drops = Drops(o);
            var usable = id is not null && flag is not null;
            switch (kindName)
            {
                case "kill":
                    var levels = Levels(o, pointer);
                    var monsters = levels.Length > 0 ? [.. levels.SelectMany(l => l.Monsters).Distinct()] : Monsters(o, pointer);
                    var count = o.Int("count", 1, 1000, true) ?? 1;
                    var called = o.Flag("called", false);
                    if (usable)
                    {
                        result = new StepDef { Id = id!, Auto = auto, Tell = tell, Kind = StepKind.Kill, Flag = flag!, TurnIn = npc, Back = back, Gives = gives, Pages = stepPages, Full = stepFull, Busy = stepBusy, Where = where, Monsters = monsters, Levels = levels, Count = count, Called = called, Shows = shows, Left = left, Missing = missing, Drops = drops };
                    }

                    break;
                case "duel":
                    var level = o.Int("opponentLevel", 1, 255) ?? 1;
                    var other = o.Flag("otherAccount", false);
                    if (usable)
                    {
                        result = new StepDef { Id = id!, Auto = auto, Tell = tell, Kind = StepKind.Duel, Flag = flag!, TurnIn = npc, Back = back, Gives = gives, Pages = stepPages, Full = stepFull, Busy = stepBusy, Where = where, OpponentLevel = level, OtherAccount = other, Shows = shows, Missing = missing, Drops = drops };
                    }

                    break;
                case "deliver":
                    var receiver = NpcName(o.Str("npc", true), $"{pointer}/npc");
                    var item = o.Int("item", 1, int.MaxValue, true) ?? 0;
                    var wanted = o.Int("count", 1, 1000, true) ?? 1;
                    if (usable && receiver is not null)
                    {
                        result = new StepDef { Id = id!, Auto = auto, Tell = tell, Kind = StepKind.Deliver, Flag = flag!, TurnIn = npc, Back = back, Gives = gives, Pages = stepPages, Full = stepFull, Busy = stepBusy, Where = where, Npc = receiver, Item = (uint)item, Count = wanted, Shows = shows, Left = left, Drops = drops };
                    }

                    break;
                case "all":
                    var inner = new List<StepDef>();
                    if (!top) Error(pointer, "bad_value", "'all' is a top-level step.");
                    if (o.Array("steps", true) is { } innerList)
                    {
                        if (innerList.GetArrayLength() is 0 or > MaxInnerSteps) Error($"{pointer}/steps", "over_limit", $"A step holds 1 to {MaxInnerSteps} steps; found {innerList.GetArrayLength()}.");
                        var i = 0;
                        foreach (var part in innerList.EnumerateArray())
                        {
                            if (i < MaxInnerSteps && Step(part, $"{pointer}/steps/{i}", top: false) is { } step) inner.Add(step);
                            i++;
                        }
                    }

                    if (usable && top)
                    {
                        result = new StepDef { Id = id!, Auto = auto, Tell = tell, Kind = StepKind.All, Flag = flag!, TurnIn = npc, Back = back, Gives = gives, Pages = stepPages, Full = stepFull, Busy = stepBusy, Where = where, Steps = [.. inner], Drops = drops };
                    }

                    break;
                case "buy":
                    var bought = o.Int("item", 1, int.MaxValue, true) ?? 0;
                    if (usable)
                    {
                        result = new StepDef { Id = id!, Auto = auto, Tell = tell, Kind = StepKind.Buy, Flag = flag!, TurnIn = npc, Back = back, Gives = gives, Pages = stepPages, Full = stepFull, Busy = stepBusy, Where = where, Item = (uint)bought, Shows = shows, Drops = drops };
                    }

                    break;
                case "equip":
                    if (!top) Error(pointer, "bad_value", "'equip' is a top-level step: it is left by what the player wears, not counted inside 'all'.");
                    if (gives.Length == 0) Error($"{pointer}/gives", "missing_field", "'equip' names the item worn in 'gives' (one for each class).");
                    if (usable && gives.Length > 0)
                    {
                        result = new StepDef { Id = id!, Auto = auto, Tell = tell, Kind = StepKind.Equip, Flag = flag!, TurnIn = npc, Back = back, Gives = gives, Pages = stepPages, Full = stepFull, Busy = stepBusy, Where = where, Shows = shows, Missing = missing, Lost = lost, Drops = drops };
                    }

                    break;
                case "skillUp":
                    if (!top) Error(pointer, "bad_value", "'skillUp' is a top-level step: it is left by the player's own act, not counted inside 'all'.");
                    if (usable)
                    {
                        result = new StepDef { Id = id!, Auto = auto, Tell = tell, Kind = StepKind.SkillUp, Flag = flag!, TurnIn = npc, Back = back, Gives = gives, Pages = stepPages, Full = stepFull, Busy = stepBusy, Where = where, Counted = o.Keys("counted").Select(k => TextKey(k, $"{pointer}/counted")!).ToArray(), Shows = shows, Drops = drops };
                    }

                    break;
                case "choose":
                    if (!top) Error(pointer, "bad_value", "'choose' is a top-level step: it is answered in a dialog, not counted inside 'all'.");
                    var choose = Choose(o, pointer);
                    if (usable && choose is not null)
                    {
                        result = new StepDef { Id = id!, Auto = auto, Tell = tell, Kind = StepKind.Choose, Flag = flag!, TurnIn = npc, Back = back, Choose = choose, Pages = stepPages, Busy = stepBusy, Where = where, Shows = shows, Drops = drops };
                    }

                    break;
                case "partyKill":
                    var partyMonsters = Monsters(o, pointer);
                    var members = o.Int("members", 2, Pallasite.API.Game.Party.PartyData.MaxMembers) ?? 2;
                    if (usable)
                    {
                        result = new StepDef { Id = id!, Auto = auto, Tell = tell, Kind = StepKind.PartyKill, Flag = flag!, TurnIn = npc, Back = back, Gives = gives, Pages = stepPages, Full = stepFull, Busy = stepBusy, Where = where, Monsters = partyMonsters, Members = members, Shows = shows, Missing = missing, Drops = drops };
                    }

                    break;
                case "talk":
                    if (!top) Error(pointer, "bad_value", "'talk' is a top-level step.");
                    if (usable && top)
                    {
                        result = new StepDef { Id = id!, Auto = auto, Tell = tell, Kind = StepKind.Talk, Flag = flag!, TurnIn = npc, Back = back, Gives = gives, Pages = stepPages, Full = stepFull, Busy = stepBusy, Where = where, Shows = shows, Drops = drops };
                    }

                    break;
                case null:
                    break;
                default:
                    Error($"{pointer}/kind", "bad_value", $"The step kind '{kindName}' is not read by this version (kill, partyKill, duel, deliver, buy, equip, skillUp, choose, talk and all are).");
                    break;
            }

            o.End();
            return result;
        }

        private static readonly string[] ClassNames = ["warrior", "ninja", "sura", "shaman"];

        /// <summary><c>choose</c>: the skill path. <c>options</c> has the two paths of each class, <c>unsure</c>, <c>sure</c> and <c>think</c> are the answers, and the rest what is said</summary>
        private ChooseDef? Choose(Obj o, string pointer)
        {
            var confirm = TextKey(o.Str("confirm", true), $"{pointer}/confirm");
            var sure = TextKey(o.Str("sure", true), $"{pointer}/sure");
            var think = TextKey(o.Str("think", true), $"{pointer}/think");
            var unsure = TextKey(o.Str("unsure", true), $"{pointer}/unsure");
            var wait = TextKey(o.Str("wait", true), $"{pointer}/wait");
            var options = new Dictionary<string, string[]>();
            if (o.Object("options", true) is { } list)
            {
                foreach (var (name, value) in list.All())
                {
                    var keys = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() : null).ToArray() : [];
                    if (Array.IndexOf(ClassNames, name) < 0) Error($"{list.Pointer}/{name}", "unknown_field", "A class is warrior, ninja, sura or shaman.");
                    else if (keys.Length != 2 || keys.Any(k => k is null)) Error($"{list.Pointer}/{name}", "bad_value", "A class has 2 paths: a list of 2 text keys.");
                    else options[name] = [TextKey(keys[0], $"{list.Pointer}/{name}")!, TextKey(keys[1], $"{list.Pointer}/{name}")!];
                }

                foreach (var name in ClassNames) if (!options.ContainsKey(name)) Error(list.Pointer, "missing_field", $"'{name}' needs its 2 paths.");
            }

            return confirm is null || sure is null || think is null || unsure is null || wait is null || options.Count != ClassNames.Length ? null : new ChooseDef(confirm, sure, think, unsure, wait, options);
        }

        private int _levelSteps;

        /// <summary><c>monstersByLevel</c>: [{ "max": 12, "monsters": [...], "text": key }, ..., { "monsters": [...], "text": key }], the last without a max; only one step has it</summary>
        private LevelDef[] Levels(Obj o, string pointer)
        {
            if (o.Array("monstersByLevel") is not { } list) return [];
            if (++_levelSteps > 1) Error($"{pointer}/monstersByLevel", "over_limit", "Only one step of a quest is chosen by level (its choice is the flag 'kind').");
            var levels = new List<LevelDef>();
            var n = list.GetArrayLength();
            if (n is 0 or > 6) Error($"{pointer}/monstersByLevel", "over_limit", $"monstersByLevel has 1 to 6 entries; found {n}.");
            var i = 0;
            var last = 0;
            foreach (var entry in list.EnumerateArray())
            {
                var at = $"{pointer}/monstersByLevel/{i}";
                if (entry.ValueKind != JsonValueKind.Object) Error(at, "bad_value", "An entry is an object.");
                else if (i < 6)
                {
                    var e = new Obj(this, entry, at);
                    var max = e.Int("max", 1, 255) ?? 0;
                    var isLast = i == n - 1;
                    if (isLast && max != 0) Error($"{at}/max", "bad_value", "The last entry has no max: it is for every level above.");
                    if (!isLast && max == 0) Error(at, "missing_field", "Every entry but the last has a 'max' level.");
                    if (max != 0 && max <= last) Error($"{at}/max", "bad_value", "The max levels go up.");
                    last = max;
                    var monsters = Monsters(e, at);
                    var text = TextKey(e.Str("text", true), $"{at}/text");
                    e.End();
                    if (monsters.Length > 0 && text is not null) levels.Add(new LevelDef(max, monsters, text));
                }

                i++;
            }

            return [.. levels];
        }

        private uint[] Monsters(Obj o, string pointer)
        {
            var monsters = new List<uint>();
            if (o.Array("monsters", true) is { } list)
            {
                if (list.GetArrayLength() is 0 or > 20) Error($"{pointer}/monsters", "over_limit", $"A step lists 1 to 20 monsters; found {list.GetArrayLength()}.");
                foreach (var m in list.EnumerateArray())
                {
                    if (m.ValueKind == JsonValueKind.Number && m.TryGetUInt32(out var vnum) && vnum > 0) monsters.Add(vnum);
                    else Error($"{pointer}/monsters", "bad_value", "A monster is its number in the monsters' table.");
                }
            }

            return [.. monsters];
        }

        /// <summary>The items that only the player who has the step gets from certain monsters, while it runs</summary>
        private DropDef[] Drops(Obj o)
        {
            var drops = new List<DropDef>();
            if (o.Array("drops") is not { } list) return [];
            if (list.GetArrayLength() > MaxDrops) Error($"{o.Pointer}/drops", "over_limit", $"A step has at most {MaxDrops} drops; found {list.GetArrayLength()}.");
            var i = 0;
            foreach (var entry in list.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    Error($"{o.Pointer}/drops/{i}", "bad_value", "A drop is an object.");
                }
                else if (i < MaxDrops)
                {
                    var d = new Obj(this, entry, $"{o.Pointer}/drops/{i}");
                    var monsters = Monsters(d, d.Pointer);
                    var item = d.Int("item", 1, int.MaxValue, true);
                    var percent = d.Int("percent", 1, 100, true);
                    var max = d.Int("max", 1, 200, true);
                    d.End();
                    if (item is { } v && percent is { } p && max is { } m) drops.Add(new DropDef(monsters, (uint)v, p, m));
                }

                i++;
            }

            return [.. drops];
        }

        private ShowDef? Shows(Obj? o)
        {
            if (o is null) return null;
            var text = TextKey(o.Str("text", true), $"{o.Pointer}/text");
            if (text is not null && !text.EndsWith(".step", StringComparison.Ordinal)) Error($"{o.Pointer}/text", "bad_value", "The text of a shown step ends in .step.");
            var kind = o.Str("kind", true) switch
            {
                "monster" => QuestStepKind.Monster,
                "item" => QuestStepKind.Item,
                "person" => QuestStepKind.Person,
                "duel" => QuestStepKind.Duel,
                "place" => QuestStepKind.Place,
                null => QuestStepKind.None,
                var other => Bad(o, other),
            };
            var total = o.Int("total", 1, 1000) ?? 0;
            o.End();
            return text is null ? null : new ShowDef(text, kind, total);
        }

        private QuestStepKind Bad(Obj o, string kind)
        {
            Error($"{o.Pointer}/kind", "bad_value", $"'{kind}' is not a kind to show (monster, item, person, duel, place).");
            return QuestStepKind.None;
        }

        /// <summary>A list of words of a closed set (the classes an item is for, the paths of a class)</summary>
        private string[] Words(Obj o, string name, params string[] allowed)
        {
            var words = new List<string>();
            if (o.Array(name) is not { } list) return [];
            foreach (var w in list.EnumerateArray())
            {
                var word = w.ValueKind == JsonValueKind.String ? w.GetString() : null;
                if (word is not null && allowed.Contains(word)) words.Add(word);
                else Error($"{o.Pointer}/{name}", "bad_value", $"'{name}' holds only: {string.Join(", ", allowed)}.");
            }

            return [.. words];
        }

        private List<ItemDef> ItemDefs(Obj o, string name)
        {
            var items = new List<ItemDef>();
            if (o.Array(name) is not { } list) return items;
            var i = 0;
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    var io = new Obj(this, item, $"{o.Pointer}/{name}/{i}");
                    var vnum = io.Int("item", 1, int.MaxValue, true);
                    var count = io.Int("count", 1, 200) ?? 1;
                    var classes = Words(io, "classes", "warrior", "ninja", "sura", "shaman");
                    var paths = Words(io, "paths", "a", "b", "none");
                    io.End();
                    if (vnum is { } v) items.Add(new ItemDef((uint)v, (byte)count, classes, paths));
                }
                else Error($"{o.Pointer}/{name}/{i}", "bad_value", "An item is an object.");
                i++;
            }

            return items;
        }

        private RewardDef? Reward(Obj? o)
        {
            if (o is null) return null;
            uint yang = 0, xp = 0;
            var percent = 0;
            if (o.Int("yang", 0, int.MaxValue) is { } y) yang = (uint)y;
            if (o.Object("xp") is { } x)
            {
                if (x.Has("percentOfMissing") == x.Has("amount")) Error(x.Pointer, "bad_value", "'xp' is one of 'amount' or 'percentOfMissing'.");
                if (x.Int("amount", 0, int.MaxValue) is { } a) xp = (uint)a;
                percent = x.Int("percentOfMissing", 1, 50) ?? 0;
                x.End();
            }

            var items = ItemDefs(o, "items");

            var pages = Pages(o, "pages");
            var serverFlag = o.Str("serverFlag");
            if (serverFlag is not null && !ServerFlagName().IsMatch(serverFlag)) Error($"{o.Pointer}/serverFlag", "bad_value", "'serverFlag' is lower case letters, digits and _, up to 32, and may end in {empire} (the kingdom of the player, 1 to 3).");
            NoticeDef? notice = null;
            if (o.Object("notice") is { } n)
            {
                var text = TextKey(n.Str("text", true), $"{n.Pointer}/text");
                var with = new List<string>();
                if (n.Array("with") is { } words)
                {
                    foreach (var word in words.EnumerateArray())
                    {
                        if (word.ValueKind != JsonValueKind.String) { Error($"{n.Pointer}/with", "bad_value", "'with' holds text keys."); continue; }
                        var key = word.GetString() ?? "";
                        if (!key.Contains("{empire}", StringComparison.Ordinal)) TextKey(key, $"{n.Pointer}/with");
                        else for (var empire = 1; empire <= 3; empire++) TextKey(key.Replace("{empire}", empire.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), $"{n.Pointer}/with");
                        with.Add(key);
                    }
                }

                n.End();
                if (text is not null) notice = new NoticeDef(text, [.. with]);
            }

            int lateBelow = 0;
            string? late = null;
            if (o.Object("late") is { } l)
            {
                lateBelow = l.Int("below", 2, 255, true) ?? 0;
                late = TextKey(l.Str("text", true), $"{l.Pointer}/text");
                l.End();
            }

            var full = TextKey(o.Str("full", true), $"{o.Pointer}/full") ?? "";
            var busy = TextKey(o.Str("busy", true), $"{o.Pointer}/busy") ?? "";
            o.End();
            return new RewardDef(yang, xp, [.. items], pages, full, busy, percent, serverFlag, notice, lateBelow, late);
        }
    }
}
