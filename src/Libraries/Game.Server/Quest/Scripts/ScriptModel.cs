using System.Numerics;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Quest.Files;

namespace Pallasite.Game.Quest.Scripts;

/// <summary>A number a script asks for: a variable, the level, a fact that is 0 or 1. <paramref name="run"/> is null outside an event</summary>
internal delegate int ScriptValue(ScriptQuest quest, ScriptRun? run);

/// <summary>A text of the script: its key in the texts of the quest, and what stands in its <c>{0}</c>, <c>{1}</c>... <see cref="ByClass"/>: one for each class (warrior, ninja, sura, shaman)</summary>
internal sealed record ScriptText(string Key, ScriptArg[] Args, ScriptText[]? ByClass = null)
{
    /// <summary>One for each kingdom, by its number: 0 for who has none, then shinsoo, chunjo and jinno</summary>
    public ScriptText[]? ByKingdom { get; init; }

    /// <summary>Every text it may be</summary>
    public IEnumerable<ScriptText> All => (ByClass ?? ByKingdom)?.SelectMany(t => t.All) ?? [this];
}

/// <summary><paramref name="Number"/>: what the mark names, the first when it may be several. <paramref name="Pointer"/>: its place, for <see cref="Files.QuestDefinition.PlaceOf"/></summary>
internal sealed record ScriptBareName(MarkKind Kind, uint Number, string Mark, string Pointer, bool ByLevel);

/// <summary>An entry of <c>by level</c>: the monsters up to a level (0 in the last one: every level above) and, when the script has them, the words for them</summary>
internal sealed record ScriptLevel(int Max, uint[] Monsters, ScriptText? Words)
{
    /// <summary>The entry that was saved as <paramref name="kind"/>, the number of its first monster; by the level when that is none of them. It allocates nothing</summary>
    public static ScriptLevel Of(ScriptLevel[] levels, int kind, int level)
    {
        foreach (var entry in levels) if (entry.Monsters[0] == (uint)kind) return entry;
        foreach (var entry in levels) if (entry.Max == 0 || level <= entry.Max) return entry;
        return levels[^1];
    }
}

/// <summary>What stands in a place of a text: a number, or another text</summary>
internal sealed record ScriptArg(ScriptValue? Number, ScriptText? Text)
{
    /// <summary>With <see cref="Number"/>: not the number is shown but a word, one for 1 and one for every other count, 0 too</summary>
    public (string One, string Many)? Words { get; init; }

    /// <summary>A saved moment: how long it is until then is shown (<see cref="ScriptQuest.Lasting"/>)</summary>
    public ScriptValue? Until { get; init; }

    /// <summary>The name of the skill he chose in this event</summary>
    public bool Skill { get; init; }

    /// <summary>What stands between the braces in the script</summary>
    public string Name { get; init; } = "";

    /// <summary>The name of an item that is another one for each class and path: four times <c>none, a, b</c></summary>
    public uint[]? Item { get; init; }

    /// <summary>The monsters of the round, where the level chooses them: the words of the entry, or the game's names</summary>
    public ScriptLevel[]? Levels { get; init; }
}

/// <summary>What an event does, one line of the script each</summary>
internal abstract record Act(int Line);

internal sealed record SayAct(int Line, ScriptText Text) : Act(Line);

internal sealed record PageAct(int Line) : Act(Line);

internal sealed record StopAct(int Line) : Act(Line);

internal sealed record AgainAct(int Line) : Act(Line);

internal sealed record IfAct(int Line, ScriptValue When, Act[] Then, Act[] Else) : Act(Line)
{
    /// <summary>The saved names its condition asks and what each holds when it is true (yes 1, no 0, else -1), for the checks of the compiler</summary>
    public (string Name, int Holds)[] Asks { get; init; } = [];
}

internal sealed record ChooseAct(int Line, ScriptOption[] Options) : Act(Line);

internal sealed record ScriptOption(ScriptText Text, ScriptValue? When, Act[] Then);

/// <summary><c>input "train"</c>: a box to write in. Another word than <paramref name="Word"/> ends the event, after <paramref name="Otherwise"/></summary>
internal sealed record InputAct(int Line, string Word, Act[]? Otherwise) : Act(Line)
{
    /// <summary>Spaces and capital letters do not count</summary>
    public bool Is(string typed) => string.Concat(typed.Where(c => !char.IsWhiteSpace(c))).Equals(string.Concat(Word.Where(c => !char.IsWhiteSpace(c))), StringComparison.OrdinalIgnoreCase);
}

/// <summary><c>choose skill "..." | "..."</c>: which of his grand master skills. With none of them the event ends after <paramref name="Otherwise"/>, and with a no at once</summary>
internal sealed record ChooseSkillAct(int Line, ScriptText Question, Act[]? Otherwise) : Act(Line);

/// <summary><c>train skill</c>: the chosen one, with one of the item he used (<see cref="Skills.GrandMasterTraining"/>). The event ends after <paramref name="Otherwise"/> when he cannot now</summary>
internal sealed record TrainSkillAct(int Line, Act[]? Otherwise) : Act(Line);

/// <summary>Sets a saved name to <paramref name="Value"/>, or adds it; the result is held between the limits</summary>
internal sealed record SetAct(int Line, string Flag, int Value, bool Adds, int Min, int Max) : Act(Line)
{
    /// <summary>The value is so many seconds after the moment it is set</summary>
    public bool FromNow { get; init; }

    /// <summary>With <see cref="FromNow"/>, <c>12 to 24 hours</c>: a whole number of units between these is drawn each time</summary>
    public (int Low, int High, int Unit)? Draw { get; init; }
}

/// <param name="Step">The number of the step, or <see cref="Beginning"/></param>
internal sealed record GoAct(int Line, int Step, bool Talk) : Act(Line)
{
    /// <summary><c>go start</c>: he is as if he had not begun, and what is saved stays</summary>
    public const int Beginning = -2;
}

internal sealed record OpenPathAct(int Line, Act[] Otherwise) : Act(Line);

internal sealed record SetPathAct(int Line, byte Path, Act[]? Otherwise) : Act(Line);

/// <summary>
/// <c>finish</c> (<paramref name="Mark"/> null when it has no name) and <c>pay</c>: what is given and what is saved with it, in one write unit. <paramref name="Go"/> is the step a
/// <c>pay</c> goes to, or -1. <c>together</c> is the same with nothing given
/// </summary>
internal sealed record PayAct(int Line, string? Mark, RewardDef Reward, SetAct[] Sets, int Go, Act[]? Otherwise) : Act(Line)
{
    /// <summary>A <c>together</c>: nothing is given and the quest goes on</summary>
    public bool Together { get; init; }

    /// <summary>A <c>finish</c>: the quest, or the round, ends with it</summary>
    public bool Finishes { get; init; }

    /// <summary>With <see cref="Finishes"/>: the prize of a hunt that is not the last one, so the next is offered</summary>
    public bool GoesOn { get; init; }

    /// <summary>What he keeps for good: it counts for as long as <see cref="Mark"/> is saved (<see cref="ScriptQuest.AddBonuses"/>)</summary>
    public ScriptBonus[] Bonuses { get; init; } = [];

    /// <summary>What is taken out of the bag in the same unit: the item (one number, or one for each class and path) and how many</summary>
    public (uint[] Items, int Count)[] Takes { get; init; } = [];

    /// <summary>The yang that is taken in the same unit</summary>
    public uint Cost { get; init; }

    /// <summary>The horse he gets with it, by its level; who has as good a one keeps his. 0: none</summary>
    public byte Horse { get; init; }

    /// <summary>His horse goes up one level. Who has none, or one of the highest level, is not paid</summary>
    public bool NextHorse { get; init; }

    /// <summary>The saved yang (<see cref="ScriptVariable.Yang"/>) that <see cref="Cost"/> is added to in the same unit</summary>
    public string? KeepsIn { get; init; }

    /// <summary>The saved yang that goes back to him in the same unit</summary>
    public string? GivesBack { get; init; }

    /// <summary>After its <c>go</c>, what the same person says in the step it went to</summary>
    public bool Talks { get; init; }

    /// <summary>What is added to the numbers of the server, in the unit of the payment</summary>
    public (string Number, int By)[] Adds { get; init; } = [];

    /// <summary>What the players of the map read when it was paid, each in his language</summary>
    public ScriptText? Notice { get; init; }

    /// <summary>The prize is drawn: <see cref="Reward"/> holds the most of each part, and every item it may give</summary>
    public ScriptPick? Pick { get; init; }

    /// <summary><c>boost</c>: bonuses for a time, one affect each</summary>
    public ScriptBoost[] Boosts { get; init; } = [];
}

/// <summary><c>boost attack 50 for 30 minutes</c>: a bonus of <see cref="ScriptBonus.Names"/> for a time. A realm allows it by name (<see cref="Extensions.QuestLimits.TimedBonuses"/>)</summary>
internal sealed record ScriptBoost(ScriptBonus Bonus, int Seconds)
{
    /// <summary>How long, as it is read: "2 h", "1 h 30 min", "30 min", "45 s"</summary>
    public string Length => string.Join(' ', new[] { (Seconds / 3600, "h"), (Seconds / 60 % 60, "min"), (Seconds % 60, "s") }
        .Where(x => x.Item1 > 0).Select(x => $"{x.Item1} {x.Item2}"));
}

/// <summary><c>pick 2, or all 10% { }</c>: some of the parts of a prize, and of each part one of what stands between its <c>or</c></summary>
/// <param name="Count">How many of the parts, each choice as likely</param>
/// <param name="All">In how many of a hundred he gets all of them</param>
internal sealed record ScriptPick(int Count, int All, RewardDef[][] Parts)
{
    /// <summary>The saved number that every draw is worked out of. No page, line or packet tells it: it is his prize, and he does not know it yet</summary>
    public const string Roll = "roll";

    public const int MaxRoll = 1_000_000_000;

    /// <summary>The prize of this number, always the same one</summary>
    public RewardDef Of(int roll)
    {
        var state = (ulong)roll;
        var (parts, many) = (Parts.ToArray(), Next(100) < All ? Parts.Length : Count);
        for (var i = 0; i < many; i++)
        {
            var j = i + Next(parts.Length - i);
            (parts[i], parts[j]) = (parts[j], parts[i]);
        }

        RewardDef[] drawn = [.. parts.Take(many).Select(or => or[Next(or.Length)])];
        return new RewardDef((uint)drawn.Sum(r => r.Yang), (uint)drawn.Sum(r => r.Experience), [.. drawn.SelectMany(r => r.Items)]);

        // SplitMix64. Not System.Random: what it draws from a seed may be another thing in the next .NET, and a hunt goes on over an update
        int Next(int below)
        {
            state += 0x9E3779B97F4A7C15;
            var z = (state ^ state >> 30) * 0xBF58476D1CE4E5B9;
            z = (z ^ z >> 27) * 0x94D049BB133111EB;
            return (int)((z ^ z >> 31) % (ulong)below);
        }
    }

    /// <summary>The most that one prize is worth, by this measure of one of its parts</summary>
    public decimal Most(Func<RewardDef, decimal> of) => Parts.Select(or => or.Max(of)).OrderDescending().Take(All > 0 ? Parts.Length : Count).Sum();

    /// <summary>What one prize gives on average, and how often an item is in it</summary>
    public (double Experience, double Yang, double Item) Average()
    {
        var (all, items) = (All / 100.0, Parts.Count(or => or[0].Items.Length > 0));
        var each = all + (1 - all) * Count / Parts.Length;
        var none = items == 0 ? 1.0 : 1 - all;
        for (var i = 0; i < Count; i++) none *= Math.Max(0, Parts.Length - items - i) / (double)(Parts.Length - i);
        return (each * Parts.Sum(or => or.Average(r => r.Experience)), each * Parts.Sum(or => or.Average(r => r.Yang)), 1 - none);
    }
}

/// <summary><c>hunts easy { }</c>: using this item gives one of these hunts, each as likely</summary>
/// <param name="Steps">The numbers of their steps</param>
internal sealed record ScriptBook(uint Item, string Name, int[] Steps, PayAct Pay)
{
    /// <summary>The counts of the two kinds that a hunt may ask for</summary>
    public static readonly string[] Counts = [ScriptHunt.Killed, "killed_2"];
}

/// <summary><c>bonus life 100</c>: a lasting bonus, by its name in <see cref="Names"/>. A realm allows it by that name, with its highest value (<see cref="Extensions.QuestLimits.LastingBonuses"/>)</summary>
internal sealed record ScriptBonus(string Name, int Value)
{
    /// <summary>All that a script can give for good, and nothing else</summary>
    public static readonly IReadOnlyDictionary<string, EApplyType> Names = new Dictionary<string, EApplyType>(StringComparer.Ordinal)
    {
        ["life"] = EApplyType.MAX_HP, ["mana"] = EApplyType.MAX_SP, ["life_percent"] = EApplyType.MAX_HP_PCT, ["mana_percent"] = EApplyType.MAX_SP_PCT,
        ["vitality"] = EApplyType.CON, ["intelligence"] = EApplyType.INT, ["strength"] = EApplyType.STR, ["dexterity"] = EApplyType.DEX,
        ["attack"] = EApplyType.ATT_GRADE_BONUS, ["defence"] = EApplyType.DEF_GRADE_BONUS, ["magic_attack"] = EApplyType.MAGIC_ATT_GRADE, ["magic_defence"] = EApplyType.MAGIC_DEF_GRADE,
        ["attack_speed"] = EApplyType.ATTACK_SPEED, ["move_speed"] = EApplyType.MOV_SPEED, ["cast_speed"] = EApplyType.CAST_SPEED,
        ["critical"] = EApplyType.CRITICAL_PCT, ["piercing"] = EApplyType.PENETRATE_PCT, ["skill_damage"] = EApplyType.SKILL_DAMAGE_BONUS, ["hit_damage"] = EApplyType.NORMAL_HIT_DAMAGE_BONUS,
        ["against_players"] = EApplyType.ATTACK_BONUS_HUMAN, ["against_monsters"] = EApplyType.ATTACK_BONUS_MONSTER,
        ["against_warriors"] = EApplyType.ATTACK_BONUS_WARRIOR, ["against_ninjas"] = EApplyType.ATTACK_BONUS_ASSASSIN,
        ["against_suras"] = EApplyType.ATTACK_BONUS_SURA, ["against_shamans"] = EApplyType.ATTACK_BONUS_SHAMAN,
        ["resist_warriors"] = EApplyType.RESIST_WARRIOR, ["resist_ninjas"] = EApplyType.RESIST_ASSASSIN, ["resist_suras"] = EApplyType.RESIST_SURA, ["resist_shamans"] = EApplyType.RESIST_SHAMAN,
        ["resist_swords"] = EApplyType.RESIST_SWORD, ["resist_two_handed"] = EApplyType.RESIST_TWO_HAND, ["resist_daggers"] = EApplyType.RESIST_DAGGER, ["resist_bells"] = EApplyType.RESIST_BELL,
        ["resist_fans"] = EApplyType.RESIST_FAN, ["resist_arrows"] = EApplyType.RESIST_BOW, ["resist_magic"] = EApplyType.RESIST_MAGIC,
        ["resist_hits"] = EApplyType.NORMAL_HIT_DEFEND_BONUS,
    };

    public EApplyType Type { get; } = Names[Name];
}

internal enum GoalKind { Kill, Talk, RaiseSkill, Count, Bring, Buy, Wear, Duel, Arrive, Hand }

/// <param name="Flag">The saved name that counts it, or null for a talk</param>
/// <param name="Npcs">Whom to talk to (one person, who may have several numbers), or whom to bring the <paramref name="Item"/> to</param>
internal sealed record ScriptGoal(GoalKind Kind, string? Flag, int Count, uint[] Monsters, uint[] Npcs, string TextKey, uint Item = 0)
{
    /// <summary>What is to be worn: one number, or one for each class and path (<see cref="ScriptArg.Item"/>)</summary>
    public uint[] Worn { get; init; } = [];

    /// <summary>For a hunt whose monsters the level chooses: the entries, rising. The first monster of each is no other entry's</summary>
    public ScriptLevel[] Levels { get; init; } = [];

    /// <summary>The monsters that count for a player whose entry was saved as <paramref name="kind"/>; by his level when that is none of them. It allocates nothing</summary>
    public uint[] Wanted(int kind, int level) => Levels.Length == 0 ? Monsters : ScriptLevel.Of(Levels, kind, level).Monsters;

    /// <summary>For a hunt: how many of his party must be near and taking part when it falls, himself too. 0: a kill counts alone</summary>
    public int Party { get; init; }

    /// <summary>For a hunt: a kill counts only for the one player who did most of the damage, and not for his party</summary>
    public bool Alone { get; init; }

    /// <summary>For a way: the places to come to, by their names in the realm's options. <see cref="Count"/> is how many</summary>
    public string[] Places { get; init; } = [];

    /// <summary>The places count one after the other: what is saved is how many were reached. Else each may be the next, and a bit for each is saved</summary>
    public bool InOrder { get; init; }

    /// <summary>How much of it is done, when this was saved for it</summary>
    public int Done(int saved) => Kind == GoalKind.Arrive && !InOrder ? BitOperations.PopCount((uint)saved & ((1u << Count) - 1)) : saved;

    /// <summary>For a hunt and for a way: it counts only while he is in the saddle</summary>
    public bool Mounted { get; init; }

    /// <summary>For a duel: the lowest level of the other one, and whether he must be of another account</summary>
    public int OtherLevel { get; init; }

    public bool OtherAccount { get; init; }
}

internal sealed class ScriptStep
{
    public required string Name { get; init; }
    public required int Index { get; init; }
    public List<ScriptGoal> Goals { get; } = [];

    /// <summary>What falls for this player only, while he is in the step</summary>
    public List<DropDef> Drops { get; } = [];

    public string? BackKey { get; set; }
    public string? BackName { get; set; }

    /// <summary>Of a hunt that an item gave him, what it asks for ("35 wolves"), one for each kind; of any other step nothing. Such a hunt he may give up</summary>
    public ScriptText[] Hunted { get; init; } = [];

    /// <summary><c>on talk</c>, by the name of the person</summary>
    public Dictionary<string, Act[]> Talks { get; } = new(StringComparer.Ordinal);

    /// <summary>The time the step lasts, or null</summary>
    public ScriptLimit? Limit { get; set; }

    /// <summary><c>on counted</c>, by the hunt that rose: it only says things</summary>
    public Dictionary<string, Act[]> Counted { get; } = new(StringComparer.Ordinal);

    /// <summary><c>on dismount</c>, <c>on placed</c> and <c>on logout</c>, by that word: they do not wait for anything</summary>
    public Dictionary<string, Act[]> Broken { get; } = new(StringComparer.Ordinal);

    /// <summary><c>on hand piece to smith</c>: what happens when this is dragged onto that person. Nothing is taken but what the event takes</summary>
    public List<ScriptHand> Hands { get; } = [];

    /// <summary>Lines of the panel that are there only while something is so</summary>
    public List<ScriptNote> Notes { get; } = [];

    public Act[]? HandOf(string person, uint item)
    {
        foreach (var hand in Hands) if (hand.Item == item && hand.Person == person) return hand.Acts;
        return null;
    }

    public Act[]? Done { get; set; }
    public Act[]? PathChosen { get; set; }

    /// <summary>A goal that the player has to do besides talking: only such a step can be done</summary>
    public bool Counts => Goals.Exists(g => g.Kind != GoalKind.Talk);
}

/// <summary><c>on hand piece to smith { }</c></summary>
internal sealed record ScriptHand(uint Item, string Person)
{
    public Act[] Acts { get; set; } = [];
}

/// <summary><c>on use stone { }</c>: the whole of a quest with no person and no step</summary>
internal sealed record ScriptUse(uint Item, string Name, Act[] Acts)
{
    /// <summary><c>on use book</c> in the <c>start</c>: it begins the quest, and one of the item goes in the same write as the first step</summary>
    public bool Begins { get; init; }
}

/// <summary><c>note "..." | "..." if now &lt; ready_at</c></summary>
internal sealed record ScriptNote(ScriptText Text, ScriptValue When);

/// <summary><c>limit until: 30 minutes { }</c></summary>
/// <param name="Flag">Where the moment it ends is saved, from when the step begins</param>
internal sealed record ScriptLimit(string Flag, int Seconds)
{
    /// <summary>What happens when it ends with a goal not reached: it always leaves the step</summary>
    public Act[] Then { get; set; } = [];
}

/// <summary><c>hunt 7: kill 10 boar or 5 wolf { yang 100 }</c>: one of a row of hunts. They are offered one at a time and in their order, each from its own level</summary>
/// <param name="Kinds">What he chooses from: the words of the answer, and the number of the step that counts it. The choice is the step he is in</param>
internal sealed record ScriptHunt(int Level, (ScriptText Answer, int Step)[] Kinds, PayAct Pay)
{
    /// <summary>Saved with each prize: the level of the last hunt that was paid. What is above it is still to come. It begins as every mark of a payment does, so a step that is gone does not take it along</summary>
    public const string PaidLevel = "paid_level";

    /// <summary>The count of the hunt he is in</summary>
    public const string Killed = "killed";
}

/// <summary>A saved variable, for the texts and the checks</summary>
internal sealed record ScriptVariable(string Name, int Min, int Max, IReadOnlyDictionary<string, int>? Words)
{
    /// <summary>It holds a moment: seconds since the start of 2026 by the clock of the server, 0 when it was never set</summary>
    public bool Time { get; init; }

    /// <summary>The end of a <c>limit</c>: the step sets it, and no event does</summary>
    public bool Limit { get; init; }

    /// <summary>The yang that a <c>take ... into</c> took from him, for a <c>give back</c>: nothing else sets it, so what goes back was his</summary>
    public bool Yang { get; init; }
}

/// <summary>A number of the whole server, or of a kingdom when its name ends in <c>{kingdom}</c> (<see cref="ServerFlags"/>)</summary>
/// <param name="Shared">Another quest may add to it too, when both say so</param>
internal sealed record ScriptServerNumber(string Number, bool Shared);

/// <summary><c>step hunt was open when part is 2 and way is 1</c>: the step now, and what was saved with the old one</summary>
internal sealed record ScriptWas(string Now, (string Flag, int Value)[] When);

/// <summary><c>pay stone was paid when step > 1</c>: the payment stands for one that was saved in other names. All of them must hold; <c>Above</c>: more than the value, else that value</summary>
internal sealed record ScriptPaidWhen(string Mark, (string Flag, int Value, bool Above)[] When);

/// <summary>A quest compiled from <c>&lt;id&gt;.quest</c>: made once at the start, shared by every player, never changed</summary>
internal sealed class ScriptDefinition
{
    public required string Id { get; init; }
    public required TextPair Title { get; init; }
    public required IReadOnlyDictionary<string, uint[]> Names { get; init; }

    /// <summary>The ones of <see cref="Names"/> that are persons</summary>
    public required string[] Persons { get; init; }

    /// <summary>Who gives it; empty for a quest that only has <see cref="Uses"/>, and for one that comes <see cref="ByItself"/></summary>
    public required string From { get; init; }

    /// <summary><c>by itself</c>: nobody gives it. While it may begin it is a line of the quest page, and a click on that is the offer</summary>
    public required bool ByItself { get; init; }

    /// <summary>The quest is a row of hunts, by rising level. Their steps are in <see cref="Steps"/></summary>
    public required ScriptHunt[] Hunts { get; init; }

    /// <summary>The hunts that an item gives, a list for each item. Their steps are in <see cref="Steps"/></summary>
    public required ScriptBook[] Books { get; init; }

    /// <summary>What happens when he uses an item, in the place of its own use</summary>
    public required ScriptUse[] Uses { get; init; }

    /// <summary>Using an item is what begins it, so each round costs one</summary>
    public bool BeginsByUse => Array.Exists(Uses, u => u.Begins);
    public required int MinLevel { get; init; }
    public required int MaxLevel { get; init; }
    public required ScriptText? TooLow { get; init; }
    public required string[] Classes { get; init; }
    public required string[] Kingdoms { get; init; }
    public required string[] After { get; init; }
    public required ScriptValue? When { get; init; }

    /// <summary>The other quests that the start asks about, in <c>after</c> and in its <c>if</c></summary>
    public required string[] Reads { get; init; }

    /// <summary>The maps that a condition names: the check says when the realm has none of that name</summary>
    public required string[] Maps { get; init; }

    /// <summary>The places it names, as the realm's options call them; with <c>{kingdom}</c> at the end, one for each (<see cref="PlaceIn"/>)</summary>
    public required string[] Places { get; init; }

    /// <summary>The same by the names of the script, for who writes them (<c>--play-quest</c>)</summary>
    public required IReadOnlyDictionary<string, string> PlaceNames { get; init; }

    /// <summary>Every place the realm must have for it</summary>
    public IEnumerable<string> AllPlaces => Places.SelectMany(p => p.EndsWith(Kingdom, StringComparison.Ordinal) ? Enumerable.Range(1, 3).Select(k => PlaceIn(p, k)!) : [p]);

    public const string Kingdom = "{kingdom}";

    /// <summary><c>mill_{kingdom}</c> is <c>mill_shinsoo</c> for the kingdom 1; null for who has no kingdom</summary>
    public static string? PlaceIn(string place, int kingdom) => !place.EndsWith(Kingdom, StringComparison.Ordinal) ? place
        : kingdom is >= 1 and <= 3 ? place[..^Kingdom.Length] + ScriptCompiler.KingdomNames[kingdom - 1] : null;

    /// <summary>What <c>saved</c> declares, without the ends of a <c>limit</c></summary>
    public required string[] Saved { get; init; }

    /// <summary>What is saved of a player, by its name: what <c>saved</c> declares and the ends of a <c>limit</c></summary>
    public required IReadOnlyDictionary<string, ScriptVariable> Variables { get; init; }

    /// <summary>The names of the game that stand in an English text without words of their own</summary>
    public required ScriptBareName[] BareNames { get; init; }
    public required Act[] Offer { get; init; }
    public required Act[]? Accepted { get; init; }
    public required ScriptText? Accept { get; init; }
    public required ScriptText? Refuse { get; init; }
    public required ScriptText? Refused { get; init; }

    /// <summary>The period it is offered in, as the realm's options call it, or null: always</summary>
    public required string? During { get; init; }

    /// <summary>The seconds after the end of <see cref="During"/> in which he may still end it; null: there is no such end</summary>
    public required int? Grace { get; init; }

    /// <summary>What the person says outside <see cref="During"/></summary>
    public required ScriptText? Away { get; init; }

    /// <summary><c>each time</c>: once in each period</summary>
    public required bool EachTime { get; init; }

    /// <summary>The moment he accepted, which only <see cref="EachTime"/> saves: the round is an old one when the period began after it</summary>
    public const string RoundAt = "round_at";

    /// <summary>Every period it names, as the realm's options call them</summary>
    public required string[] Periods { get; init; }

    /// <summary>The same by the names of the script</summary>
    public required IReadOnlyDictionary<string, string> PeriodNames { get; init; }

    /// <summary>What it answers between two rounds: of a daily quest always there, of one that is <see cref="EachTime"/> perhaps not</summary>
    public required ScriptText? Rest { get; init; }

    /// <summary>It is done again and again, one round for each day or period</summary>
    public bool Rounds => Rest is not null || EachTime;

    /// <summary>It is offered again as soon as it ends: it is never done</summary>
    public required bool Repeats { get; init; }

    /// <summary>Its prizes can be had more than once: <c>daily</c>, <c>each time</c> or <c>repeats</c></summary>
    public bool ComesAgain => Rounds || Repeats;

    /// <summary>By their names in the script</summary>
    public required IReadOnlyDictionary<string, ScriptServerNumber> ServerNumbers { get; init; }

    public required ScriptText? Full { get; init; }
    public required ScriptText? Busy { get; init; }
    public required ScriptStep[] Steps { get; init; }
    public required IReadOnlyList<PayAct> Pays { get; init; }

    /// <summary>The lasting bonuses, each with the mark of the payment that gave it</summary>
    public required (string Mark, ScriptBonus Bonus)[] Bonuses { get; init; }

    /// <summary>The number of every item the script takes out of a bag</summary>
    public required uint[] Taken { get; init; }

    /// <summary>Every text of the script by its key; the texts file of a realm replaces the ones that have a name (<see cref="ScriptCompiler.IsPositionKey"/>)</summary>
    public required IReadOnlyDictionary<string, TextPair> Texts { get; init; }

    /// <summary>Old names of steps (<c>was</c>) to the ones they have now: the first whose old numbers are these</summary>
    public required IReadOnlyDictionary<string, List<ScriptWas>> StepWas { get; init; }

    /// <summary>Old saved names to the ones they have now: goals and ends of a <c>limit</c> of several steps may have been one</summary>
    public required IReadOnlyDictionary<string, List<string>> FlagWas { get; init; }

    /// <summary>Payments that were made before they had a mark of their own</summary>
    public required IReadOnlyList<ScriptPaidWhen> PaidWhen { get; init; }

    /// <summary>What only <see cref="StepWas"/> and <see cref="PaidWhen"/> still ask: once they were asked, it goes</summary>
    public required string[] OldFlags { get; init; }

    public ScriptStep? StepNamed(string name)
    {
        foreach (var step in Steps) if (step.Name == name) return step;
        return null;
    }
}
