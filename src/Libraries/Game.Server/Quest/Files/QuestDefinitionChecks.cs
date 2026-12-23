using Pallasite.Game.Content;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;

using Pallasite.Game.Extensions;

namespace Pallasite.Game.Quest.Files;

/// <summary>What a definition needs from a realm: the same checks at the start of a server and in <c>--check-quests</c>. A null service is not checked</summary>
internal static class QuestDefinitionChecks
{
    public static List<ContentFault> Faults(QuestDefinition d, QuestTexts? texts, IMonsterManager? monsters, IItemManager? items, QuestLimits limits)
    {
        var faults = new List<ContentFault>();
        void Fault(string pointer, string code, string message) => faults.Add(new ContentFault(d.Source, pointer, code, "error", message));
        if (texts is not null)
        {
            if (!texts.HasFile(d.Id)) Fault("", "file_unreadable", $"quests/{d.Id}.json (the texts) is missing.");
            else foreach (var key in d.TextKeys.Order(StringComparer.Ordinal)) if (texts.Find(d.Id, key) is null) Fault("", "unknown_text_key", $"The text key '{key}' is not in the texts of {d.Id}.");
        }

        if (monsters is not null)
        {
            foreach (var (name, npc) in d.Npcs) if (monsters.GetMonster(npc) is not { Type: EEntityType.NPC }) Fault($"/npcs/{name}", "unknown_npc", $"NPC {npc} is not in the monsters' table, or is not an NPC.");
            foreach (var monster in d.KillIds.Order()) if (monsters.GetMonster(monster) is null) Fault("/steps", "unknown_monster", $"Monster {monster} is not in the monsters' table.");
        }

        foreach (var step in d.Steps)
        {
            var at = $"/steps/{Array.IndexOf(d.Steps, step)}";
            foreach (var part in step.Parts)
            {
                if (part.Kind == StepKind.Deliver && items is not null && items.GetItem(part.Item) is null) Fault(at, "unknown_item", $"Item {part.Item} is not in the items' table.");
            }

            if (step.Drops.Length > limits.MaxDropsPerStep) Fault($"{at}/drops", "over_limit", $"{step.Drops.Length} drops on one step; Game:Quests:Limits:MaxDropsPerStep is {limits.MaxDropsPerStep}.");
            for (var i = 0; i < step.Drops.Length; i++)
            {
                var drop = step.Drops[i];
                if (drop.Percent > limits.MaxDropPercent) Fault($"{at}/drops/{i}/percent", "over_limit", $"A drop of {drop.Percent} %; Game:Quests:Limits:MaxDropPercent is {limits.MaxDropPercent}.");
                if (drop.Max > limits.MaxItemCount) Fault($"{at}/drops/{i}/max", "over_limit", $"A drop up to {drop.Max} of an item; Game:Quests:Limits:MaxItemCount is {limits.MaxItemCount}.");
                if (items is not null && items.GetItem(drop.Item) is null) Fault($"{at}/drops/{i}/item", "unknown_item", $"Item {drop.Item} is not in the items' table.");
                if (monsters is not null) foreach (var monster in drop.Monsters) if (monsters.GetMonster(monster) is null) Fault($"{at}/drops/{i}/monsters", "unknown_monster", $"Monster {monster} is not in the monsters' table.");
            }
        }

        if (d.Reward is { } reward)
        {
            if (reward.Yang > limits.MaxYang) Fault("/reward/yang", "over_limit", $"The reward gives {reward.Yang} yang; Game:Quests:Limits:MaxYang is {limits.MaxYang}.");
            if (reward.Items.Length > limits.MaxItemsPerReward) Fault("/reward/items", "over_limit", $"The reward gives {reward.Items.Length} items; Game:Quests:Limits:MaxItemsPerReward is {limits.MaxItemsPerReward}.");
            for (var i = 0; i < reward.Items.Length; i++)
            {
                if (reward.Items[i].Count > limits.MaxItemCount) Fault($"/reward/items/{i}/count", "over_limit", $"{reward.Items[i].Count} of an item; Game:Quests:Limits:MaxItemCount is {limits.MaxItemCount}.");
                if (items is not null && items.GetItem(reward.Items[i].Item) is null) Fault($"/reward/items/{i}/item", "unknown_item", $"Item {reward.Items[i].Item} is not in the items' table.");
            }
        }

        return faults;
    }
}
