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

    /// <summary>The code of a prize that a shop pays too much for: the prices are the realm's, so a shipped quest with it is left out</summary>
    public const string PrizeWorthCode = "prize_worth";

    public const uint QuestPropertyMask = (uint)(EAntiFlags.GIVE | EAntiFlags.SELL | EAntiFlags.SAFEBOX | EAntiFlags.MYSHOP | EAntiFlags.DROP);

    internal static string WhyNotOrdinary(bool tradeable) => tradeable ? "What a quest drops is an item that only quests use." : "A quest's drop is bound to its owner, so this would bind it for everybody.";

    /// <param name="dutyNpcs">NPCs that sell or keep things (a shop): a quest on such a person is a warning, not an error</param>
    /// <param name="sold">What the shops of the realm sell, when they are known</param>
    /// <param name="made">What its crafts make</param>
    /// <param name="neverNpcs">The NPCs with a duty of the system that no quest may use, built in: the realm's own list is added here</param>
    public static void Check(QuestDefinition d, QuestTexts? texts, IMonsterManager? monsters, IItemManager? items, QuestLimits limits, IReadOnlySet<uint> neverNpcs, ContentReport report, IReadOnlySet<uint>? dutyNpcs = null, IReadOnlySet<uint>? ordinary = null, IReadOnlyDictionary<string, QuestPlace>? places = null, GameOptions? game = null, Alchemist.AlchemistFile? alchemist = null, Periods.PeriodsOptions? periods = null, IReadOnlySet<uint>? sold = null, IReadOnlySet<uint>? made = null)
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
            foreach (var monster in d.KillIds.Order()) if (monsters.GetMonster(monster) is null) Fault($"/monsters/{monster}", "unknown_monster", $"Monster {monster} is not in the monsters' table.");
        }

        for (var s = 0; s < d.Script.Steps.Length; s++)
        {
            var step = d.Script.Steps[s];
            var at = $"/steps/{s}";
            foreach (var part in step.Goals)
            {
                if (part.Kind is not (Scripts.GoalKind.Bring or Scripts.GoalKind.Hand)) continue;
                if (part.Count > limits.MaxItemCount) Fault(at, "over_limit", $"{part.Count} of an item asked; Game:Quests:Limits:MaxItemCount is {limits.MaxItemCount}.");
                if (items is null) continue;
                if (items.GetItem(part.Item) is not { } asked) Fault(at, "unknown_item", $"Item {part.Item} is not in the items' table.");
                // what is left after a feast counts at the next one, so it must be his own: what this quest drops is bound at the start, another item is what the table says
                else if (d.Script is { During: not null, Repeats: false } && (d.Script.Rounds || d.Script.Grace is not null) && !d.Script.Steps.Any(x => x.Drops.Any(o => o.Item == part.Item && !o.Tradeable)))
                {
                    var open = (EAntiFlags)(QuestPropertyMask & ~asked.AntiFlags);
                    if (open != 0)
                        Fault(at, "tradeable_goal", $"Item {part.Item} is not bound (its flags lack {open}), so some could be kept or bought for the next period. Ask for one that the quest drops, or bind it in the items' table.");
                    // ponytail: what falls in this period is not looked for all year too, because 'ordinary' already holds both. Keep the two apart if a realm mixes them
                    else if (sold?.Contains(part.Item) == true || ordinary?.Contains(part.Item) == true && periods?.Drops.Any(x => x.Item == part.Item && x.Period.Equals(d.Script.During, StringComparison.OrdinalIgnoreCase)) != true)
                        report.Warn(d.Source, d.PlaceOf(at), "all_year_goal", $"Item {part.Item} can be had all year (a shop, a drop table, a chest or a craft), so before the period too. Ask for one that only the quest or its period drops.");
                }
            }

            // what it asks to buy or to wear
            foreach (var goal in step.Goals)
            {
                if (items is null || goal.Kind is not (Scripts.GoalKind.Buy or Scripts.GoalKind.Wear)) continue;
                foreach (var item in goal.Kind == Scripts.GoalKind.Buy ? [goal.Item] : goal.Worn.Distinct())
                {
                    if (items.GetItem(item) is not { } proto) Fault(at, "unknown_item", $"Item {item} is not in the items' table.");
                    else if (goal.Kind == Scripts.GoalKind.Wear && proto.WearFlags == 0) Fault(at, ContentCodes.BadValue, $"Item {item} cannot be put on.");
                }
            }

            if (step.Drops.Count > limits.MaxDropsPerStep) Fault($"{at}/drops", "over_limit", $"{step.Drops.Count} drops on one step; Game:Quests:Limits:MaxDropsPerStep is {limits.MaxDropsPerStep}.");
            for (var i = 0; i < step.Drops.Count; i++)
            {
                var drop = step.Drops[i];
                if (drop.Percent > limits.MaxDropPercent) Fault($"{at}/drops/{i}/percent", "over_limit", $"A drop of {drop.Percent} %; Game:Quests:Limits:MaxDropPercent is {limits.MaxDropPercent}.");
                else if (drop.Percent > limits.MaxDropPercentWithoutBring && !step.Goals.Exists(g => g.Kind is Scripts.GoalKind.Bring or Scripts.GoalKind.Hand && g.Item == drop.Item))
                    Fault($"{at}/drops/{i}/percent", "over_limit", $"This falls {drop.Percent} % of the time and nobody in this step asks for it, so it has no end. Add a goal that brings it to somebody, or write {limits.MaxDropPercentWithoutBring} % or less (Game:Quests:Limits:MaxDropPercentWithoutBring).");
                if (drop.Max > limits.MaxItemCount) Fault($"{at}/drops/{i}/max", "over_limit", $"A drop up to {drop.Max} of an item; Game:Quests:Limits:MaxItemCount is {limits.MaxItemCount}.");
                if (items is not null)
                {
                    if (items.GetItem(drop.Item) is not { } proto) Fault($"{at}/drops/{i}/item", "unknown_item", $"Item {drop.Item} is not in the items' table.");
                    else if (ordinary?.Contains(drop.Item) == true) Fault($"{at}/drops/{i}/item", OrdinaryItemCode, $"Item {drop.Item} is named by a drop table, a chest or a craft (refining, brewing, the jewellery ores, the Alchemist) of this realm: an ordinary item. {WhyNotOrdinary(drop.Tradeable)}");
                    else if (drop.Tradeable) Tradeable(proto, $"{at}/drops/{i}/item");
                    else if ((proto.AntiFlags & QuestPropertyMask) != QuestPropertyMask) report.Warn(d.Source, d.PlaceOf($"{at}/drops/{i}/item"), ContentCodes.BadValue, $"Note: item {drop.Item} lacks some of the flags that keep a quest's item to its owner; the server binds it at the start.");
                }
                if (monsters is not null) foreach (var monster in drop.Monsters) if (monsters.GetMonster(monster) is null) Fault($"{at}/drops/{i}/monsters", "unknown_monster", $"Monster {monster} is not in the monsters' table.");
            }
        }

        // it falls without an end for who gives it away, so a price at a shop's person would be yang without an end. A quest that is done once ends some day, with
        // its step: a warning. One that can be done again never does: a fault
        void Tradeable(API.Core.Models.ItemData proto, string pointer)
        {
            if ((proto.AntiFlags & (uint)EAntiFlags.GIVE) != 0) report.Warn(d.Source, d.PlaceOf(pointer), ContentCodes.BadValue, $"The drop of item {proto.Id} is 'tradeable', and the items' table of this realm does not let anybody give it away.");
            if ((proto.AntiFlags & (uint)EAntiFlags.SELL) == 0 && World.Shop.SellPrice(proto, 1) is > 0 and var price)
                Endless($"every shop pays {price} yang for it: whoever sells it", "no shop buys");
            // he does not take what is bound, so this is for a tradeable one only: a quest's own weapon may be dropped
            if (alchemist is not null && (proto.AntiFlags & PlayerUtils.WayOut.Trade) == 0 && Alchemist.AlchemistRules.Takes(alchemist, proto))
                Endless("the Alchemist gives fragments for it (its kind and level are among those he takes): whoever hands it over", "he does not take");

            void Endless(string who, string other)
            {
                var why = $"The drop of item {proto.Id} is 'tradeable' and {who} finds another, as often as he likes";
                if (d.Script.Repeats || d.Script.Rounds) Fault(pointer, ContentCodes.BadValue, $"{why}, and this quest can be done again and again. Leave out 'tradeable', or choose an item that {other}.");
                else report.Warn(d.Source, d.PlaceOf(pointer), ContentCodes.BadValue, $"{why}.");
            }
        }

        foreach (var place in places is null ? [] : d.Script.AllPlaces)
            if (!places!.ContainsKey(place)) Fault($"/places/{place}", UnknownPlaceCode, $"The realm has no place '{place}'. Write where it is in its options: Game:Quests:Places:{place} with Map, X, Y and Radius.");

        foreach (var period in periods is null ? [] : d.Script.Periods)
            if (!periods!.Dates.ContainsKey(period)) Fault($"/periods/{period}", "unknown_period", $"The realm has no period '{period}'. It has {(periods.Dates.Count == 0 ? "none" : string.Join(", ", periods.Dates.Keys.Order(StringComparer.OrdinalIgnoreCase)))}. Write its dates in the options: Game:Periods:Dates:{period} with Start and End. One of last year stays there with its old dates.");

        foreach (var item in items is null ? [] : d.Script.Taken) if (items!.GetItem(item) is null) Fault($"/takes/{item}", "unknown_item", $"Item {item} is not in the items' table.");

        foreach (var use in items is null ? [] : d.Script.Uses)
        {
            if (items!.GetItem(use.Item) is not { } used) continue;
            if (used.WearFlags != 0) Fault($"/takes/{use.Item}", ContentCodes.BadValue, $"Item {use.Item} is put on when it is used, so 'on use {use.Name}' would never happen.");
            else if (PacketHandlers.Game.ItemUseHandler.HasOwnUse(used, game ?? new GameOptions()))
                report.Warn(d.Source, d.PlaceOf($"/takes/{use.Item}"), "hides_use", $"Item {use.Item} has a use of its own in the server, and 'on use {use.Name}' takes its place: whoever uses it gets only what the script does.");
        }

        var (maxYang, yangOption) = limits.YangLimit(d.Script.ComesAgain);
        var (maxExperience, experienceOption) = limits.ExperienceLimit(d.Script.ComesAgain);

        void Paid(Scripts.PayAct pay, string at)
        {
            var reward = pay.Reward;
            if (reward.Yang > maxYang) Fault($"{at}/yang", "over_limit", $"The reward gives {reward.Yang} yang; Game:Quests:Limits:{yangOption} is {maxYang}.");
            var most = pay.Pick is { } pick ? (int)pick.Most(r => r.Items.Length) : ItemDef.MostForOne(reward.Items);
            if (most > Math.Min(limits.MaxItemsPerReward, Pallasite.API.Packets.Quest.QuestPage.MaxItems)) Fault($"{at}/items", "over_limit", $"The reward gives {most} items; the most is {Math.Min(limits.MaxItemsPerReward, Pallasite.API.Packets.Quest.QuestPage.MaxItems)} (Game:Quests:Limits:MaxItemsPerReward is {limits.MaxItemsPerReward}, and the window shows 6).");
            if (reward.Experience > maxExperience) Fault($"{at}/xp", "over_limit", $"The reward gives {reward.Experience} experience; Game:Quests:Limits:{experienceOption} is {maxExperience}.");
            if (reward.PercentOfMissing > limits.MaxExperiencePercent) Fault($"{at}/xp", "over_limit", $"The reward gives {reward.PercentOfMissing} % of the missing experience; Game:Quests:Limits:MaxExperiencePercent is {limits.MaxExperiencePercent}.");
            if (reward.PercentOfLevel > limits.MaxExperiencePercent) Fault($"{at}/xp", "over_limit", $"The reward gives {reward.PercentOfLevel} % of the experience of a level; Game:Quests:Limits:MaxExperiencePercent is {limits.MaxExperiencePercent}.");
            foreach (var (bonus, _) in pay.Boosts)
            {
                if (!limits.TimedBonuses.TryGetValue(bonus.Name, out var mostBoost))
                    Fault($"{at}/boost", "over_limit", $"This gives '{bonus.Name}' for a time, and this realm allows no script to. Game:Quests:Limits:TimedBonuses:{bonus.Name} is the most one prize may give.");
                else if (bonus.Value > mostBoost) Fault($"{at}/boost", "over_limit", $"This gives {bonus.Value} of '{bonus.Name}' for a time; Game:Quests:Limits:TimedBonuses:{bonus.Name} is {mostBoost}.");
            }

            for (var i = 0; i < reward.Items.Length; i++) Reward(reward.Items[i].Item, reward.Items[i].Count, $"{at}/items/{i}");
        }

        for (var i = 0; i < d.Script.Pays.Count; i++) Paid(d.Script.Pays[i], $"/pays/{i}");
        var pays = d.Script.Pays.Select((p, i) => (Mark: p.Mark ?? "", p.Reward, At: $"/pays/{i}", Pay: p)).ToArray();
        if (d.Script.Repeats && d.Script.BeginsByUse) Begun();
        else if (d.Script.Repeats && items is not null) for (var i = 0; i < d.Script.Pays.Count; i++) Exchanged(d.Script.Pays[i], $"/pays/{i}");
        if (!d.Start.Daily) return;

        // a round pays each payment on the way once and one of the ways to its end: the most of each, together
        // A round of 'each time' has the limits of a day, or the part of them that a shorter period is of a day: the next one may begin the same day
        var ofDay = d.Script.EachTime && periods?.LengthOf(d.Script.During!) is { } length && length < TimeSpan.FromDays(1) ? (decimal)length.Ticks / TimeSpan.TicksPerDay : 1;
        var (mostYang, mostPercent) = ((long)(limits.MaxYangDaily * ofDay), (long)(limits.MaxExperiencePercentDaily * ofDay));
        var round = d.Script.EachTime ? "A round of this quest, once 'each time'," : "A round of this daily quest";
        var shrunk = ofDay < 1 ? $", and for a period of {Scripts.ScriptQuest.Lasting((long)(ofDay * 86400))} its part of a day is {{0}}" : "";
        RoundOfYang(round, mostYang, Limit("MaxYangDaily", limits.MaxYangDaily, mostYang));
        Round(r => r.PercentOfMissing + r.PercentOfLevel, mostPercent, limits.MaxExperiencePercentDaily, "xp", pays.Any(p => p.Reward.PercentOfLevel > 0) ? "% of the experience of a level" : "% of the missing experience", "MaxExperiencePercentDaily");

        string Limit(string name, long whole, long most) => $"Game:Quests:Limits:{name} is {whole}{string.Format(System.Globalization.CultureInfo.InvariantCulture, shrunk, most)}.";

        void Round(Func<RewardDef, long> of, long most, long whole, string field, string what, string limit)
        {
            var sum = pays.GroupBy(p => p.Mark, StringComparer.Ordinal).Sum(g => g.Max(p => of(p.Reward)));
            if (sum > most) Fault($"{pays.MaxBy(p => of(p.Reward)).At}/{field}", "over_limit", $"{round} gives {sum} {what}; {Limit(limit, whole, most)}");
        }

        // the yang of a round with what a shop pays for its items, for the class and path that get the most
        decimal RoundOfYang(string round, long mostYang, string limit)
        {
            var yang = Players().Max(who => pays.GroupBy(p => p.Mark, StringComparer.Ordinal).Sum(g => g.Max(p => Whole(p.Pay, who))));
            if (yang <= mostYang) return yang;
            var alone = pays.GroupBy(p => p.Mark, StringComparer.Ordinal).Sum(g => g.Max(p => (long)p.Reward.Yang));
            var at = pays.MaxBy(p => Players().Max(who => Whole(p.Pay, who))).At;
            if (alone > mostYang) Fault($"{at}/yang", "over_limit", $"{round} gives {alone} yang; {limit}");
            else Fault($"{at}/items", PrizeWorthCode, $"{round} gives {Up(yang)} yang, with what a shop pays for its items; {limit} Give less, or an item that no shop buys.");
            return yang;
        }

        // one of the item for each round, as often as he has one: so the yang of a round is held to the limit of one prize, and the item must not be there without an end
        void Begun()
        {
            // a payment that is over it alone was said above
            var most = pays.Any(p => p.Reward.Yang > maxYang) ? maxYang : RoundOfYang("Each item used", maxYang, $"Game:Quests:Limits:{yangOption} is {maxYang}.");
            var experience = d.Script.Pays.Any(p => p.Reward.Experience > 0 || p.Reward.PercentOfMissing > 0 || p.Reward.PercentOfLevel > 0);
            foreach (var use in d.Script.Uses)
            {
                var at = $"/takes/{use.Item}";
                if (sold?.Contains(use.Item) == true) Fault(at, QuestCheck.BookSourceCode, $"A shop of this realm sells item {use.Item}, which begins a quest that 'repeats': whoever buys it has the prize as often as he likes. Take it out of the shop, or make the quest 'daily'.");
                if (made?.Contains(use.Item) == true) Fault(at, QuestCheck.BookSourceCode, $"A craft of this realm (brewing, refining or the Alchemist) makes item {use.Item}, which begins a quest that 'repeats': a prize without an end. Take it out of the craft, or make the quest 'daily'.");
                if (!experience && Worth(use.Item, 1) is var price && price > most)
                    report.Warn(d.Source, d.PlaceOf(at), PrizeWorthCode, $"A shop pays {decimal.ToInt64(price)} yang for item {use.Item}, more than the {Up(most)} that this quest gives for it: everybody would sell it.");
            }
        }

        // yang without an end: who can do it again at once sells the prize and pays for the next one with it
        void Exchanged(Scripts.PayAct pay, string at)
        {
            var (given, taken) = Players().Select(who => (Given: Prize(pay.Reward, who), Taken: pay.Cost + pay.Takes.Sum(t => Worth(t.Items.Length == 1 ? t.Items[0] : t.Items[who], t.Count)))).MaxBy(x => x.Given - x.Taken);
            if (given > taken) Fault($"{at}/items", PrizeWorthCode, $"A shop pays {Up(given)} yang for what this 'finish' gives, and what it takes is worth {decimal.ToInt64(taken)} ({pay.Cost} yang, the rest what a shop pays for the items; an item that no shop buys counts as nothing). This quest 'repeats', so that is yang without an end: take more, or give an item that no shop buys.");
        }

        // each class on each path that may have the quest, as the number of its item in a list by class
        IEnumerable<int> Players() => Enumerable.Range(0, Scripts.ScriptCompiler.ClassNames.Length * Scripts.ScriptCompiler.PathNames.Length)
            .Where(who => d.Script.Classes.Length == 0 || d.Script.Classes.Contains(Scripts.ScriptCompiler.ClassNames[who / Scripts.ScriptCompiler.PathNames.Length]));

        decimal Prize(RewardDef reward, int who) => reward.Items.Where(i => i.IsFor(Scripts.ScriptCompiler.ClassNames[who / Scripts.ScriptCompiler.PathNames.Length], Scripts.ScriptCompiler.PathNames[who % Scripts.ScriptCompiler.PathNames.Length])).Sum(i => Worth(i.Item, i.Count));

        // the yang of a prize with what a shop pays for its items; of a drawn one, the highest that may come
        decimal Whole(Scripts.PayAct pay, int who) => pay.Pick?.Most(r => r.Yang + Prize(r, who)) ?? pay.Reward.Yang + Prize(pay.Reward, who);

        // what a shop pays, by the full stack: it rounds each sale down, and who does it again sells them together. What this quest drops is bound, so nobody sells it
        decimal Worth(uint item, int count)
        {
            if (items?.GetItem(item) is not { } proto || (proto.AntiFlags & PlayerUtils.WayOut.Sale) != 0 || d.Script.Steps.Any(s => s.Drops.Any(x => x.Item == item && !x.Tradeable))) return 0;
            var stack = PlayerUtils.Inventory.MostInOnePlace(proto.Flags);
            return World.Shop.SellPrice(proto, (byte)stack) * count / (decimal)stack;
        }

        static long Up(decimal yang) => decimal.ToInt64(decimal.Ceiling(yang));
    }
}
