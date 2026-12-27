using Pallasite.Game.Content;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Quest.Files;

/// <summary>What a definition needs from a realm: the same checks at the start of a server and in <c>--check-quests</c>. A null service is not checked</summary>
internal static class QuestDefinitionChecks
{
    /// <summary>What the server sets on an item that a quest drops: not given, not sold, not stored, not put in a private shop or on the market, not dropped on the ground</summary>
    /// <summary>The code of a drop that the realm's own tables name: a fault of the realm's tables, so a shipped quest with it is left out</summary>
    public const string OrdinaryItemCode = "ordinary_item";

    /// <summary>The code of a place that the realm's options do not have: a shipped quest with it is left out</summary>
    public const string UnknownPlaceCode = "unknown_place";

    public const uint QuestPropertyMask = (uint)(EAntiFlags.GIVE | EAntiFlags.SELL | EAntiFlags.SAFEBOX | EAntiFlags.MYSHOP | EAntiFlags.DROP);

    /// <param name="dutyNpcs">NPCs that sell or keep things (a shop): a quest on such a person is a warning, not an error</param>
    /// <param name="neverNpcs">The NPCs with a duty of the system that no quest may use, built in: the realm's own list is added here</param>
    public static void Check(QuestDefinition d, QuestTexts? texts, IMonsterManager? monsters, IItemManager? items, QuestLimits limits, IReadOnlySet<uint> neverNpcs, ContentReport report, IReadOnlySet<uint>? dutyNpcs = null, IReadOnlySet<uint>? ordinary = null, IReadOnlyDictionary<string, QuestPlace>? places = null, GameOptions? game = null)
    {
        void Fault(string pointer, string code, string message) => report.Error(d.Source, d.PlaceOf(pointer), code, message);
        var neverItems = limits.ItemsNeverGiven;
        var never = new HashSet<uint>(neverNpcs);
        never.UnionWith(limits.NpcsNeverUsed);
        foreach (var (name, npc) in d.Npcs) if (never.Contains(npc)) Fault($"/npcs/{name}", "bad_value", $"NPC {npc} has a duty of the system (or the realm lists it in NpcsNeverUsed): no quest of a file uses it.");

        if (dutyNpcs is not null)
        {
            foreach (var (name, npc) in d.Npcs) if (dutyNpcs.Contains(npc)) report.Warn(d.Source, d.PlaceOf($"/npcs/{name}"), ContentCodes.BadValue, $"NPC {npc} has a shop: the quest shares the person with it (his own work goes on for what the quest does not ask for).");
        }

        void Reward(uint item, int count, string at)
        {
            if (count > limits.MaxItemCount) Fault($"{at}/count", "over_limit", $"{count} of an item; Game:Quests:Limits:MaxItemCount is {limits.MaxItemCount}.");
            if (Array.IndexOf(neverItems, item) >= 0) Fault($"{at}/item", "bad_value", $"Item {item} is never given by a quest (Game:Quests:Limits:ItemsNeverGiven).");
            if (items is null) return;
            if (items.GetItem(item) is not { } proto)
            {
                Fault($"{at}/item", "unknown_item", $"Item {item} is not in the items' table.");
                return;
            }

            if (proto.Type == 0) Fault($"{at}/item", "bad_value", $"Item {item} has no type: money is yang, not an item.");
            var most = PlayerUtils.Inventory.MostInOnePlace(proto.Flags);
            if (count > most) Fault($"{at}/count", "over_limit", $"{count} of item {item}, more than one place holds ({most}).");
        }

        if (texts is not null)
        {
            if (!texts.HasFile(d.Id)) Fault("", "file_unreadable", $"quests/{d.Id}.json (the texts) is missing.");
            else foreach (var key in d.TextKeys.Order(StringComparer.Ordinal)) if (texts.Find(d.Id, key) is null) Fault("", "unknown_text_key", $"The text key '{key}' is not in the texts of {d.Id}.");
        }

        if (monsters is not null)
        {
            foreach (var (name, npc) in d.Npcs) if (monsters.GetMonster(npc) is not { Type: EEntityType.NPC }) Fault($"/npcs/{name}", "unknown_npc", $"NPC {npc} is not in the monsters' table, or is not an NPC.");
            foreach (var monster in d.KillIds.Order()) if (monsters.GetMonster(monster) is null) Fault(d.Script is null ? "/steps" : $"/monsters/{monster}", "unknown_monster", $"Monster {monster} is not in the monsters' table.");
        }

        foreach (var step in d.Steps)
        {
            var at = $"/steps/{Array.IndexOf(d.Steps, step)}";
            foreach (var part in step.Parts)
            {
                if (part.Kind != StepKind.Deliver) continue;
                if (part.Count > limits.MaxItemCount) Fault(at, "over_limit", $"{part.Count} of an item asked; Game:Quests:Limits:MaxItemCount is {limits.MaxItemCount}.");
                if (items is not null && items.GetItem(part.Item) is null) Fault(at, "unknown_item", $"Item {part.Item} is not in the items' table.");
            }

            // what a script asks to buy or to wear; what it asks to bring is among the parts above
            foreach (var goal in d.Script?.StepNamed(step.Id)?.Goals ?? [])
            {
                if (items is null || goal.Kind is not (Scripts.GoalKind.Buy or Scripts.GoalKind.Wear)) continue;
                foreach (var item in goal.Kind == Scripts.GoalKind.Buy ? [goal.Item] : goal.Worn.Distinct())
                {
                    if (items.GetItem(item) is not { } proto) Fault(at, "unknown_item", $"Item {item} is not in the items' table.");
                    else if (goal.Kind == Scripts.GoalKind.Wear && proto.WearFlags == 0) Fault(at, ContentCodes.BadValue, $"Item {item} cannot be put on.");
                }
            }

            for (var i = 0; i < step.Gives.Length; i++) Reward(step.Gives[i].Item, step.Gives[i].Count, $"{at}/gives/{i}");
            if (step.Drops.Length > limits.MaxDropsPerStep) Fault($"{at}/drops", "over_limit", $"{step.Drops.Length} drops on one step; Game:Quests:Limits:MaxDropsPerStep is {limits.MaxDropsPerStep}.");
            for (var i = 0; i < step.Drops.Length; i++)
            {
                var drop = step.Drops[i];
                if (drop.Percent > limits.MaxDropPercent) Fault($"{at}/drops/{i}/percent", "over_limit", $"A drop of {drop.Percent} %; Game:Quests:Limits:MaxDropPercent is {limits.MaxDropPercent}.");
                else if (drop.Percent > limits.MaxDropPercentWithoutBring && !step.Parts.Any(p => p.Kind == StepKind.Deliver && p.Item == drop.Item))
                    Fault($"{at}/drops/{i}/percent", "over_limit", $"This falls {drop.Percent} % of the time and nobody in this step asks for it, so it has no end. Add a goal that brings it to somebody, or write {limits.MaxDropPercentWithoutBring} % or less (Game:Quests:Limits:MaxDropPercentWithoutBring).");
                if (drop.Max > limits.MaxItemCount) Fault($"{at}/drops/{i}/max", "over_limit", $"A drop up to {drop.Max} of an item; Game:Quests:Limits:MaxItemCount is {limits.MaxItemCount}.");
                if (items is not null)
                {
                    if (items.GetItem(drop.Item) is not { } proto) Fault($"{at}/drops/{i}/item", "unknown_item", $"Item {drop.Item} is not in the items' table.");
                    else if (ordinary?.Contains(drop.Item) == true) Fault($"{at}/drops/{i}/item", OrdinaryItemCode, $"Item {drop.Item} is named by a drop table, a chest or a refine recipe of this realm: an ordinary item. A quest's drop is bound to its owner, so this would bind it for everybody.");
                    else if ((proto.AntiFlags & QuestPropertyMask) != QuestPropertyMask) report.Warn(d.Source, d.PlaceOf($"{at}/drops/{i}/item"), ContentCodes.BadValue, $"Note: item {drop.Item} lacks some of the flags that keep a quest's item to its owner; the server binds it at the start.");
                }
                if (monsters is not null) foreach (var monster in drop.Monsters) if (monsters.GetMonster(monster) is null) Fault($"{at}/drops/{i}/monsters", "unknown_monster", $"Monster {monster} is not in the monsters' table.");
            }
        }

        foreach (var place in places is null ? [] : d.Script?.AllPlaces ?? [])
            if (!places!.ContainsKey(place)) Fault($"/places/{place}", UnknownPlaceCode, $"The realm has no place '{place}'. Write where it is in its options: Game:Quests:Places:{place} with Map, X, Y and Radius.");

        foreach (var item in items is null ? [] : d.Script?.Taken ?? []) if (items!.GetItem(item) is null) Fault($"/takes/{item}", "unknown_item", $"Item {item} is not in the items' table.");

        foreach (var use in items is null ? [] : d.Script?.Uses ?? [])
        {
            if (items!.GetItem(use.Item) is not { } used) continue;
            if (used.WearFlags != 0) Fault($"/takes/{use.Item}", ContentCodes.BadValue, $"Item {use.Item} is put on when it is used, so 'on use {use.Name}' would never happen.");
            else if (PacketHandlers.Game.ItemUseHandler.HasOwnUse(used, game ?? new GameOptions()))
                report.Warn(d.Source, d.PlaceOf($"/takes/{use.Item}"), "hides_use", $"Item {use.Item} has a use of its own in the server, and 'on use {use.Name}' takes its place: whoever uses it gets only what the script does.");
        }

        void Paid(RewardDef reward, string at)
        {
            if (reward.Yang > limits.MaxYang) Fault($"{at}/yang", "over_limit", $"The reward gives {reward.Yang} yang; Game:Quests:Limits:MaxYang is {limits.MaxYang}.");
            var most = ItemDef.MostForOne(reward.Items);
            if (most > Math.Min(limits.MaxItemsPerReward, Pallasite.API.Packets.Quest.QuestPage.MaxItems)) Fault($"{at}/items", "over_limit", $"The reward gives {most} items; the most is {Math.Min(limits.MaxItemsPerReward, Pallasite.API.Packets.Quest.QuestPage.MaxItems)} (Game:Quests:Limits:MaxItemsPerReward is {limits.MaxItemsPerReward}, and the window shows 6).");
            if (reward.Experience > limits.MaxExperience) Fault($"{at}/xp", "over_limit", $"The reward gives {reward.Experience} experience; Game:Quests:Limits:MaxExperience is {limits.MaxExperience}.");
            if (reward.PercentOfMissing > limits.MaxExperiencePercent) Fault($"{at}/xp", "over_limit", $"The reward gives {reward.PercentOfMissing} % of the missing experience; Game:Quests:Limits:MaxExperiencePercent is {limits.MaxExperiencePercent}.");
            for (var i = 0; i < reward.Items.Length; i++) Reward(reward.Items[i].Item, reward.Items[i].Count, $"{at}/items/{i}");
        }

        if (d.Reward is { } last) Paid(last, "/reward");
        for (var i = 0; i < (d.Script?.Pays.Count ?? 0); i++) Paid(d.Script!.Pays[i].Reward, $"/pays/{i}");
        if (!d.Start.Daily) return;

        // a round pays each payment on the way once and one of the ways to its end: the most of each, together
        var pays = d.Script?.Pays.Select((p, i) => (Mark: p.Mark ?? "", p.Reward, At: $"/pays/{i}")).ToArray() ?? (d.Reward is { } only ? [("", only, "/reward")] : []);
        Round(r => r.Yang, limits.MaxYangDaily, "yang", "yang", "MaxYangDaily");
        Round(r => r.PercentOfMissing, limits.MaxExperiencePercentDaily, "xp", "% of the missing experience", "MaxExperiencePercentDaily");

        void Round(Func<RewardDef, long> of, long most, string field, string what, string limit)
        {
            var sum = pays.GroupBy(p => p.Mark, StringComparer.Ordinal).Sum(g => g.Max(p => of(p.Reward)));
            if (sum > most) Fault($"{pays.MaxBy(p => of(p.Reward)).At}/{field}", "over_limit", $"A round of this daily quest gives {sum} {what}; Game:Quests:Limits:{limit} is {most}.");
        }
    }
}
