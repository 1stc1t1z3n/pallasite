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
    public const string DefinitionSuffix = ".quest.json";

    /// <summary>
    /// Reads <c>quests/shipped/*.quest.json</c> (what the server ships) and <c>quests/*.quest.json</c> (the realm's): a realm's definition replaces the
    /// shipped one of the same id whole. Every fault of every file is gathered and a faulty, unreadable or doubled file stops the start with all of them
    /// (<see cref="FatalLoadException"/>), as for the dungeons: nothing runs in the place of a quest that is wrong. Only <c>"enabled": false</c> switches a
    /// quest off, and that file must be right too. Loaded here only: a change needs a restart
    /// </summary>
    private async Task LoadDefinitionsAsync(CancellationToken token)
    {
        if (_serviceProvider.GetService<IFileProvider>() is not { } files) return;
        var report = new ContentReport();
        var shipped = await ReadDefinitionsAsync(files, "quests/shipped", report, token);
        var realm = await ReadDefinitionsAsync(files, "quests", report, token);
        if (report.HasErrors) throw Stop(report);
        foreach (var id in shipped.Keys.Concat(realm.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var use = realm.GetValueOrDefault(id) ?? shipped.GetValueOrDefault(id)!;
            if (!use.Enabled)
            {
                _logger.LogInformation("Quest {Id} is off: \"enabled\": false in {Source}", id, use.Source);
                continue;
            }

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

    private static string Describe(ContentFault f) => $"{f.File}{f.Pointer}: {f.Code}: {f.Message}";

    private static async Task<Dictionary<string, QuestDefinition>> ReadDefinitionsAsync(IFileProvider files, string path, ContentReport report, CancellationToken token)
    {
        var result = new Dictionary<string, QuestDefinition>(StringComparer.Ordinal);
        var folder = files.GetDirectoryContents(path);
        if (!folder.Exists) return result;
        var found = folder.Where(f => !f.IsDirectory && f.Name.EndsWith(DefinitionSuffix, StringComparison.Ordinal)).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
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
                bytes = ContentFiles.Read(Path.GetDirectoryName(physical)!, physical, QuestDefinitionReader.MaxBytes, own);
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
            if (QuestDefinitionReader.Read(label, bytes, report) is { } definition && !result.TryAdd(definition.Id, definition))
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
        var report = new ContentReport();
        var limits = _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Quests.Limits ?? new QuestLimits();
        var never = new HashSet<uint>();
        if (_serviceProvider.GetService<Teleporters.TeleporterManager>() is { } teleporters) never.UnionWith(teleporters.All.Select(t => t.Npc));
        if (_serviceProvider.GetService<Pallasite.Game.Dungeons.DungeonManager>() is { } dungeons) never.UnionWith(dungeons.GuardNpcs);
        var shops = _serviceProvider.GetService<INpcShopProvider>()?.Shops.Select(x => x.Monster).ToHashSet() ?? [];
        foreach (var registered in _quests.Values.Where(r => r.Definition is not null))
        {
            var d = registered.Definition!;
            QuestDefinitionChecks.Check(d, _serviceProvider.GetService<QuestTexts>(), _serviceProvider.GetService<IMonsterManager>(), _serviceProvider.GetService<IItemManager>(), limits, never, report, shops);
            foreach (var after in d.Start.After)
            {
                if (!_ids.ContainsKey(after)) report.Error(d.Source, "/start/after", ContentCodes.BadValue, $"'after' names the quest '{after}', which is neither a file nor a quest of the server.");
            }
        }

        foreach (var warning in report.Faults.Where(f => f.Severity == ContentFault.Warning)) _logger.LogWarning("quests: {Fault}", Describe(warning));
        if (report.HasErrors) throw Stop(report);
    }

    private void RegisterDefinition(QuestDefinition definition)
    {
        var key = $"file:{definition.Id}";
        if (_ids.ContainsKey(definition.Id)) throw new FatalLoadException($"{definition.Source}: the id '{definition.Id}' belongs to another quest");
        _ids[definition.Id] = key;
        _quests[key] = new Registered(null, definition.Id, [], definition);
        _logger.LogInformation("Registered quest {Id} from {Source} ({Hash})", definition.Id, definition.Source, definition.Hash);
    }
}
