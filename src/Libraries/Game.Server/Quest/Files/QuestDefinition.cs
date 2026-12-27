namespace Pallasite.Game.Quest.Files;

/// <summary>A text key ending in <c>.{map}</c> has a line for each map and one for the rest</summary>
internal static class MapKey
{
    public const string Suffix = ".{map}";
}

internal enum StepKind { Kill, Duel, Deliver, All, Talk, PartyKill, Buy, Equip, SkillUp, Choose }

/// <summary>A step of a definition (docs/design/quests/quests-from-files.md, 2.2). Read once at the start, shared by all players, never changed</summary>
internal sealed class StepDef
{
    public required string Id { get; init; }
    public required StepKind Kind { get; init; }

    /// <summary>The flag that counts it: the step's id unless the file names another</summary>
    public required string Flag { get; init; }

    /// <summary>Top-level steps: the name (in <see cref="QuestDefinition.Npcs"/>) of the NPC that takes the step in</summary>
    public string? TurnIn { get; init; }

    /// <summary>The line of the quest panel when the step is done: go back to the person who takes it in</summary>
    public string? Back { get; init; }

    public uint[] Monsters { get; init; } = [];
    public int Count { get; init; } = 1;
    public bool Called { get; init; }
    public int OpponentLevel { get; init; }
    public bool OtherAccount { get; init; }

    /// <summary><c>partyKill</c>: the members of the group that must be near the victim, counting the player (at least 2)</summary>
    public int Members { get; init; }

    /// <summary>The step is left when its events are done, with no NPC to turn it in to: the quest moves on to the next step at once</summary>
    public bool Auto { get; init; }

    /// <summary><c>choose</c>: the question of the skill path, its answers and what is said around them</summary>
    public ChooseDef? Choose { get; init; }

    /// <summary>A chat line told to the player when an <see cref="Auto"/> step has moved the quest on (nothing else says where to go next)</summary>
    public string? Tell { get; init; }

    /// <summary><c>equip</c>: what is said when the item was given once more already and the player has none: buy one</summary>
    public string? Lost { get; init; }

    public ShowDef? Shows { get; init; }

    /// <summary>The text said at the turn-in while a count is not done, with the number left as <c>{0}</c></summary>
    public string? Left { get; init; }

    /// <summary>The text said at the turn-in while a step without a count (a duel) is not done</summary>
    public string? Missing { get; init; }

    public StepDef[] Steps { get; init; } = [];

    /// <summary><c>kill</c> by level: the monsters are chosen once, when the quest begins, by the player's level, and saved as the flag <c>kind</c> (the first monster of the entry)</summary>
    public LevelDef[] Levels { get; init; } = [];

    /// <summary><c>deliver</c>: the NPC (a name in <see cref="QuestDefinition.Npcs"/>) the item is dragged onto, and the item</summary>
    public string? Npc { get; init; }

    public uint Item { get; init; }

    /// <summary>Items that drop for the player who has this step, while it runs</summary>
    public DropDef[] Drops { get; init; } = [];

    /// <summary>Top-level step that is not the last: what is given and said when the person takes it in (the last step's are the quest's reward)</summary>
    public ItemDef[] Gives { get; init; } = [];

    public string[][] Pages { get; init; } = [];

    /// <summary>What is said when <see cref="Gives"/> does not fit in the bag, or the player is busy</summary>
    public string? Full { get; init; }

    public string? Busy { get; init; }

    /// <summary>A text key said after the <see cref="Left"/> line; a key ending in <c>.{map}</c> has a line for each map and one for the rest</summary>
    public string[] Where { get; init; } = [];

    /// <summary>For <c>skillUp</c>: said instead of <see cref="Where"/> when a point already counts (spent before the step began), so nobody is told to spend one that is spent</summary>
    public string[] Counted { get; init; } = [];

    /// <summary>What the step is done by: its inner steps for <c>all</c>, itself otherwise</summary>
    public StepDef[] Parts => _parts ??= Kind == StepKind.All ? Steps : [this];

    private StepDef[]? _parts;
}

/// <summary>One entry of <c>monstersByLevel</c>: up to <paramref name="Max"/> (the last entry has none: 0), the monsters that count and the text that names them</summary>
internal sealed record LevelDef(int Max, uint[] Monsters, string Text);

/// <summary>The skill path asked of the player: <paramref name="Options"/> are the two paths of each class (a key by class name), the rest are text keys</summary>
internal sealed record ChooseDef(string Confirm, string Sure, string Think, string Unsure, string Wait, IReadOnlyDictionary<string, string[]> Options);

internal sealed record DropDef(uint[] Monsters, uint Item, int Percent, int Max);

/// <summary>What a step shows in the quest panel: its text (<c>.step</c>), its kind, and the total (0: the step's count)</summary>
internal sealed record ShowDef(string Text, QuestStepKind Kind, int Total);

/// <summary>The question that ends the first pages of a quest a person offers: accept or not now. Null keys: the server's own texts (Texts.Quests)</summary>
internal sealed record AskDef(string? Accept, string? NotNow, string? Declined);

internal sealed record StartDef(string[] Npcs, int MinLevel, int MaxLevel, string? TooLow, string[] After, string[][] Pages, bool Daily = false, string? Rest = null, (string Flag, int Value)[]? Flags = null, AskDef? Ask = null);

internal sealed record ItemDef(uint Item, byte Count, string[] Classes, string[] Paths)
{
    /// <summary>Whether a player of this class and skill path (<c>none</c>, <c>a</c>, <c>b</c>) gets it; an empty list is everybody</summary>
    public bool IsFor(string @class, string path) => (Classes.Length == 0 || Array.IndexOf(Classes, @class) >= 0) && (Paths.Length == 0 || Array.IndexOf(Paths, path) >= 0);

    /// <summary>The most items one player gets of a list where some are for a class or a path only</summary>
    public static int MostForOne(ItemDef[] items) =>
        Scripts.ScriptCompiler.ClassNames.Max(c => Scripts.ScriptCompiler.PathNames.Max(p => items.Count(i => i.IsFor(c, p))));
}

internal sealed record RewardDef(uint Yang, uint Experience, ItemDef[] Items, string[][] Pages, string Full, string Busy, int PercentOfMissing = 0, string? ServerFlag = null, NoticeDef? Notice = null, int LateBelow = 0, string? Late = null);

/// <summary>A notice for the players of the map where the quest was paid: the text, and the keys of the words it holds as <c>{0}</c>, <c>{1}</c>... (<c>{empire}</c> in a key is the kingdom of the player, 1 to 3). At most one a minute for a map</summary>
internal sealed record NoticeDef(string Text, string[] With);

internal sealed class QuestDefinition
{
    public required string Id { get; init; }
    public bool Enabled { get; init; } = true;
    public required IReadOnlyDictionary<string, uint> Npcs { get; init; }
    public required StartDef Start { get; init; }
    public required StepDef[] Steps { get; init; }
    public required RewardDef? Reward { get; init; }

    /// <summary>Where it was read from, for the log: <c>quests/shipped/sino_06.quest.json</c></summary>
    public string Source { get; init; } = "";

    /// <summary>The first 12 hex characters of the SHA-256 of the file, for the log</summary>
    public string Hash { get; init; } = "";

    /// <summary>Every text key the file names: they must be in the texts file, in both languages</summary>
    public required IReadOnlyCollection<string> TextKeys { get; init; }

    /// <summary>The monsters that any kill step asks for (the first test of a kill event)</summary>
    public required HashSet<uint> KillIds { get; init; }

    /// <summary>The quest is a script (<c>&lt;id&gt;.quest</c>): this runs, and the rest of the definition is what the checks and the other quests need to know of it</summary>
    public Scripts.ScriptDefinition? Script { get; init; }

    /// <summary>For a script: where in the file the things are that <see cref="QuestDefinitionChecks"/> names by a pointer</summary>
    public IReadOnlyDictionary<string, string>? Places { get; init; }

    /// <summary>The place of a fault as the author of the file knows it: the pointer itself, or the line and column of a script</summary>
    public string PlaceOf(string pointer)
    {
        if (Places is null) return pointer;
        for (var at = pointer; at.Length > 0; at = at[..at.LastIndexOf('/')]) if (Places.TryGetValue(at, out var place)) return place;
        return "";
    }

    public StepDef? StepNamed(string name)
    {
        foreach (var step in Steps) if (step.Id == name) return step;
        return null;
    }
}
