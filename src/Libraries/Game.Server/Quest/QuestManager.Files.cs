using Pallasite.Game.Content;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest.Files;

namespace Pallasite.Game.Quest;

/// <summary>The quests that come from files (docs/design/quests/quests-from-files.md): found at the start, checked at the first player</summary>
internal sealed partial class QuestManager
{
    /// <summary>
    /// Reads <c>quests/shipped/*.quest</c> (what the server ships) and <c>quests/*.quest</c> (the realm's): a realm's definition replaces the
    /// shipped one of the same id whole. Every fault of every file is gathered and a faulty, unreadable or doubled file stops the start with all of them
    /// (<see cref="FatalLoadException"/>), as for the dungeons: nothing runs in the place of a quest that is wrong, and a quest in JSON, the form before, is a fault too. Loaded here only: a change needs a restart
    /// </summary>
    internal async Task LoadDefinitionsAsync(CancellationToken token)
    {
        if (_serviceProvider.GetService<IFileProvider>() is not { } files) return;
        var report = new ContentReport();
        var shipped = await ReadDefinitionsAsync(files, "quests/shipped", report, token);
        var realm = await ReadDefinitionsAsync(files, "quests", report, token);
        if (report.HasErrors) throw Stop(report);
        // players may be in a ride, or have bonuses, that only the old file knew: without the realm's script they would lose them
        Replaced("horse_tests.json", "horse_training", "its rides, hunts and big tests stand in quests/horse_training.quest now (docs/docs/Guides/horse-training.md)");
        Replaced("biologist.json", "biologist", "its levels stand in quests/biologist.quest now (docs/docs/Guides/biologist.md)");

        void Replaced(string old, string quest, string now)
        {
            if (!files.GetFileInfo(old).Exists) return;
            if (!realm.ContainsKey(quest)) throw new FatalLoadException($"{old} is no longer read: {now}. Write that script for this realm, then take {old} away");
            _logger.LogWarning("{Old} is no longer read: {Now}. The realm has that script: take {Old} away", old, now, old);
        }

        _loaded.Clear();
        foreach (var id in shipped.Keys.Concat(realm.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var use = realm.GetValueOrDefault(id) ?? shipped.GetValueOrDefault(id)!;
            _loaded.Add(use);
            RegisterDefinition(use);
        }
    }

    /// <summary>The start stops with every fault at once (the first twenty in the message, all of them in the log)</summary>
    private FatalLoadException Stop(ContentReport report)
    {
        var faults = report.Faults.Where(f => f.Severity == ContentFault.Error).ToArray();
        foreach (var fault in faults) _logger.LogError("quests: {Fault}", Describe(fault));
        return new FatalLoadException($"quests: {faults.Length} faults; first: {string.Join(" | ", faults.Take(20).Select(Describe))}");
    }

    /// <summary>The quests from files that run</summary>
    internal int FileQuestCount => _quests.Values.Count(r => r.Definition is not null);

    /// <summary>Every definition read</summary>
    private readonly List<QuestDefinition> _loaded = [];

    private static string Describe(ContentFault f) => $"{f.File}{f.Pointer}: {f.Code}: {f.Message}";

    private static async Task<Dictionary<string, QuestDefinition>> ReadDefinitionsAsync(IFileProvider files, string path, ContentReport report, CancellationToken token)
    {
        var result = new Dictionary<string, QuestDefinition>(StringComparer.Ordinal);
        var folder = files.GetDirectoryContents(path);
        if (!folder.Exists) return result;
        var found = folder.Where(f => !f.IsDirectory && QuestDefinition.IsQuest(f.Name)).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        if (found.Count > ContentFiles.MaxFiles)
        {
            report.Error(path, "", ContentCodes.TooManyFiles, $"{found.Count} files: at most {ContentFiles.MaxFiles} are read");
            found.RemoveRange(ContentFiles.MaxFiles, found.Count - ContentFiles.MaxFiles);
        }

        foreach (var info in found)
        {
            var label = $"{path}/{info.Name}";
            byte[]? bytes;
            if (info.PhysicalPath is { } physical)
            {
                // the shared safe reading: inside its folder, no link out, the size before the bytes
                var own = new ContentReport();
                bytes = ContentFiles.Read(Path.GetDirectoryName(physical)!, physical, Scripts.ScriptCompiler.MaxBytes, own);
                foreach (var fault in own.Faults) report.Error(label, fault.Pointer, fault.Code, fault.Message);
            }
            else
            {
                try
                {
                    await using var stream = info.CreateReadStream();
                    using var memory = new MemoryStream();
                    await stream.CopyToAsync(memory, token);
                    bytes = memory.ToArray();
                }
                catch (IOException)
                {
                    report.Error(label, "", ContentCodes.FileUnreadable, "the file cannot be read");
                    bytes = null;
                }
            }

            if (bytes is null) continue;
            if (QuestDefinition.Read(label, bytes, report) is { } definition && !result.TryAdd(definition.Id, definition))
            {
                report.Error(label, "", ContentCodes.DuplicateId, $"The id '{definition.Id}' is in another file of the same folder.");
            }
        }

        return result;
    }

    /// <summary>
    /// What a definition needs from this realm, checked once at the end of loading (the texts, the monsters, the items, the teleporters and the dungeons are
    /// read by then): its NPCs and monsters exist, its items exist and are within the limits, every text key is in its texts, and every <c>after</c> names a
    /// quest that exists. Any fault stops the start, with all of them
    /// </summary>
    internal void ValidateDefinitions()
    {
        WarnOfUnknownOff();
        var report = new ContentReport();
        var game = _serviceProvider.GetService<IOptions<GameOptions>>()?.Value ?? new GameOptions();
        var options = game.Quests;
        var limits = options.Limits;
        var never = new HashSet<uint>();
        if (_serviceProvider.GetService<Teleporters.TeleporterManager>() is { } teleporters) never.UnionWith(teleporters.All.Select(t => t.Npc));
        var guards = _serviceProvider.GetService<Pallasite.Game.Dungeons.DungeonManager>()?.GuardNpcs.ToHashSet() ?? [];
        var shops = _serviceProvider.GetService<INpcShopProvider>()?.Shops ?? [];
        var shopNpcs = shops.Select(x => x.Monster).ToHashSet();
        var (ordinary, made) = (OrdinaryItems.Of(_serviceProvider), OrdinaryItems.MadeIn(_serviceProvider));
        var alchemist = _serviceProvider.GetService<Alchemist.AlchemistService>()?.File;
        var sold = shops.SelectMany(x => x.Items).Select(i => i.Item).ToHashSet();
        var dungeonPrizes = _serviceProvider.GetService<Pallasite.Game.Dungeons.DungeonManager>()?.PrizeItems.ToHashSet() ?? [];
        uint[] elsewhere = [.. _serviceProvider.GetService<Drops.SpecialItemGroups>()?.NamedItems ?? [], .. dungeonPrizes, .. game.Periods.Drops.Select(x => x.Item)];
        var left = new Dictionary<string, string>(StringComparer.Ordinal);
        var texts = _serviceProvider.GetService<QuestTexts>();
        var monsters = _serviceProvider.GetService<IMonsterManager>();
        var items = _serviceProvider.GetService<IItemManager>();
        if (texts is not null) Files.QuestCheck.AddScripts(_loaded, texts, report); // the files are read by now, and theirs come first
        foreach (var registered in _quests.Values.Where(r => r.Definition is not null).OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            var d = registered.Definition!;
            var own = new ContentReport();
            QuestDefinitionChecks.Check(d, texts, monsters, items, limits, never, own, shopNpcs, ordinary, options.Places, game, alchemist, game.Periods, sold, made);
            // a step may go on with the guard of a dungeon (docs/design/quests/quest-language.md); an offer on him would never be heard
            if (d.Script.From.Length > 0 && d.Script.Names[d.Script.From].Any(guards.Contains))
                own.Error(d.Source, d.PlaceOf("/start"), ContentCodes.BadValue, $"'{d.Script.From}' is the guard of a dungeon: a quest may go on with him, but cannot begin with him.");
            PlainDrops(d, own, sold, dungeonPrizes);
            foreach (var use in d.Script is { Repeats: true, BeginsByUse: true } ? d.Script.Uses.Where(u => elsewhere.Contains(u.Item)) : [])
                own.Warn(d.Source, d.PlaceOf($"/takes/{use.Item}"), Files.QuestCheck.BookSourceCode, $"Item {use.Item}, which begins this quest, also comes from a chest, a dungeon's prize or a period's drop. Count those too: each item is one more prize.");
            var errors = own.Faults.Where(f => f.Severity == ContentFault.Error).ToArray();
            // a shipped file whose people, monsters or items this realm's tables do not have is not for this realm: the quest is left out, the start goes on
            if (errors.Length > 0 && d.Source.StartsWith("quests/shipped/", StringComparison.Ordinal) && errors.All(f => f.Code is "unknown_npc" or QuestDefinitionChecks.OrdinaryItemCode or QuestDefinitionChecks.UnknownPlaceCode or QuestDefinitionChecks.PrizeWorthCode or ContentCodes.UnknownMonster or ContentCodes.UnknownItem))
            {
                left[d.Id] = $"{errors[0].Message}{(errors.Length > 1 ? $" (and {errors.Length - 1} more)" : "")}";
                continue;
            }

            foreach (var fault in own.Faults) report.Add(fault.File, fault.Pointer, fault.Code, fault.Severity, fault.Message);
        }

        // a quest that comes after one that was left out is left out as well, said in the same line
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var d in _quests.Values.Select(r => r.Definition).OfType<QuestDefinition>().Where(d => !left.ContainsKey(d.Id)))
            {
                if (d.Start.After.FirstOrDefault(left.ContainsKey) is { } gone)
                {
                    left[d.Id] = $"it comes after '{gone}', which is left out";
                    changed = true;
                }
            }
        }

        foreach (var d in _quests.Values.Select(r => r.Definition).OfType<QuestDefinition>().Where(d => !left.ContainsKey(d.Id)))
        {
            foreach (var after in d.Start.After)
            {
                if (!_ids.ContainsKey(after)) report.Error(d.Source, d.PlaceOf("/start/after"), ContentCodes.BadValue, $"'after' names the quest '{after}', which is neither a file nor a quest of the server.");
            }
        }

        foreach (var id in left.Keys)
        {
            _ids.Remove(id);
            _quests.Remove($"file:{id}");
        }

        _loaded.RemoveAll(d => left.ContainsKey(d.Id)); // what a quest left out would drop is not bound
        if (left.Count > 0) _logger.LogWarning("Quests left out (the data of this realm does not have what they need): {Quests}", string.Join("; ", left.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}: {x.Value}")));

        Files.QuestCheck.ServerFlagClashes(_loaded, report);
        Files.QuestCheck.UseClashes(_loaded, report);
        Files.QuestCheck.GivenAgain(_loaded, report);
        Files.QuestCheck.DropClashes(_loaded, report);
        Files.QuestCheck.LastingBonuses(_loaded, limits, report);
        if (!report.HasErrors) BindDrops();
        foreach (var warning in report.Faults.Where(f => f.Severity == ContentFault.Warning)) _logger.LogWarning("quests: {Fault}", Describe(warning));
        if (report.HasErrors) throw Stop(report);
    }

    /// <summary>A name in <c>Game:Quests:Off</c> that is no quest's turns nothing off: the quest that was meant runs, so it is said</summary>
    private void WarnOfUnknownOff()
    {
        foreach (var id in _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Quests.Off ?? [])
            if (!_quests.Values.Any(q => q.Id == id)) _logger.LogWarning("Game:Quests:Off names '{Id}', which is the id of no quest of this server: it turns nothing off", id);
    }

    /// <summary>
    /// The danger of binding what a quest drops is a typo that binds an ordinary item for everybody. A drop that a shop sells, or that a dungeon's prize, another
    /// quest's prize or another quest's delivery names, is plainly not a quest's item: a fault of the realm's tables for a shipped file (the quest is left out),
    /// of the file for a realm's own. What the realm's crafts take is in <see cref="OrdinaryItems"/>.
    /// What is not compared: events, and the other plugins' own rewards, which this server does not list
    /// </summary>
    private void PlainDrops(QuestDefinition d, ContentReport own, HashSet<uint> sold, HashSet<uint> dungeonPrizes)
    {
        var others = _loaded.Where(o => o != d).SelectMany(OwnItems).ToHashSet();
        for (var s = 0; s < d.Script.Steps.Length; s++)
        {
            for (var i = 0; i < d.Script.Steps[s].Drops.Count; i++)
            {
                var (item, tradeable) = (d.Script.Steps[s].Drops[i].Item, d.Script.Steps[s].Drops[i].Tradeable);
                var why = sold.Contains(item) ? "is sold by a shop"
                    : dungeonPrizes.Contains(item) ? "is the prize of a dungeon"
                    : others.Contains(item) ? "is the prize or the delivery of another quest" : null;
                if (why is not null) own.Error(d.Source, d.PlaceOf($"/steps/{s}/drops/{i}/item"), QuestDefinitionChecks.OrdinaryItemCode, $"Item {item} {why}: an ordinary item of this realm. {QuestDefinitionChecks.WhyNotOrdinary(tradeable)}");
            }
        }
    }

    /// <summary>
    /// What a quest drops is quest property: the server sets <see cref="QuestDefinitionChecks.QuestPropertyMask"/> on the item in its own table, in memory, so
    /// every way out (<see cref="PlayerUtils.WayOut"/>) holds, for a quest of today and for one of tomorrow. One line in the log lists what it bound.
    /// The "up to" of a drop counts what he carries: with an item that can be given away or stored, a quest drops it without an end. So a drop is bound unless
    /// its script says <c>tradeable</c>: then the item keeps the flags of the table, and the chance is all that holds it back. The flags are the item's, for every
    /// quest, so two drops of one item say the same (<see cref="Files.QuestCheck.DropClashes"/>)
    /// </summary>
    private void BindDrops()
    {
        var items = _serviceProvider.GetService<IItemManager>();
        var bound = new List<uint>();
        foreach (var item in _loaded.SelectMany(d => d.Script.Steps).SelectMany(s => s.Drops).Where(x => !x.Tradeable).Select(x => x.Item).Distinct())
        {
            if (items?.GetItem(item) is not { } proto) continue;
            proto.AntiFlags |= QuestDefinitionChecks.QuestPropertyMask;
            bound.Add(item);
        }

        if (bound.Count > 0) _logger.LogInformation("Quests: {Count} items bound to their owner (not given, sold, stored, put in a shop or on the ground): {Items}", bound.Count, string.Join(", ", bound));
    }

    /// <summary>Every item number the quests from files give, ask for or drop</summary>
    internal IEnumerable<uint> FileItems => _loaded.SelectMany(d => OwnItems(d).Concat(d.Script.Steps.SelectMany(s => s.Drops).Select(x => x.Item)));

    // with what its 'take' lines, its 'on hand' and its 'on use' take
    private static IEnumerable<uint> OwnItems(QuestDefinition d) =>
        d.Script.Pays.SelectMany(p => p.Reward.Items).Select(i => i.Item).Concat(d.Script.Steps.SelectMany(s => s.Goals).Where(g => g.Kind is Scripts.GoalKind.Bring or Scripts.GoalKind.Hand).Select(g => g.Item)).Concat(d.Script.Taken);

    private void RegisterDefinition(QuestDefinition definition)
    {
        var key = $"file:{definition.Id}";
        if (_ids.ContainsKey(definition.Id)) throw new FatalLoadException($"{definition.Source}: the id '{definition.Id}' belongs to another quest");
        _ids[definition.Id] = key;
        _quests[key] = new Registered(null, definition.Id, [], definition);
        _logger.LogInformation("Registered quest {Id} from {Source} ({Hash})", definition.Id, definition.Source, definition.Hash);
    }
}
