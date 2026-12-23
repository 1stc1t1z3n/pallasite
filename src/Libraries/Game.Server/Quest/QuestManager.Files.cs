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
    /// shipped one of the same id whole. A file with a fault switches off only its quest, and the shipped one runs in its place; the exception is
    /// <c>"enabled": false</c> in the realm's file, which counts even if the rest of the file is faulty. Loaded here only: a change needs a restart
    /// </summary>
    private async Task LoadDefinitionsAsync(CancellationToken token)
    {
        if (_serviceProvider.GetService<IFileProvider>() is not { } files) return;
        var shipped = await ReadDefinitionsAsync(files, "quests/shipped", token);
        var realm = await ReadDefinitionsAsync(files, "quests", token);
        var kinds = shipped.Keys.Concat(realm.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        foreach (var id in kinds)
        {
            realm.TryGetValue(id, out var own);
            shipped.TryGetValue(id, out var ours);
            if (own is { Off: true })
            {
                _logger.LogInformation("Quest {Id} is off: the realm's file says \"enabled\": false", id);
                continue;
            }

            var use = own?.Definition ?? ours?.Definition;
            var fallback = own?.Definition is not null ? ours?.Definition : null;
            if (use is null)
            {
                _logger.LogError("Quest {Id} is off: {Faults}", id, string.Join("; ", (own?.Faults ?? ours?.Faults ?? []).Where(f => f.Severity == ContentFault.Error).Take(3).Select(Describe)));
                continue;
            }

            if (own is { Definition: null }) _logger.LogError("Quest {Id}: the realm's file has faults, the shipped one runs: {Faults}", id, string.Join("; ", own.Faults.Where(f => f.Severity == ContentFault.Error).Take(3).Select(Describe)));
            if (!use.Enabled)
            {
                _logger.LogInformation("Quest {Id} is off: \"enabled\": false in {Source}", id, use.Source);
                continue;
            }

            try
            {
                RegisterDefinition(use, fallback);
            }
            catch (InvalidOperationException e)
            {
                _logger.LogError("{Problem}", e.Message);
            }
        }
    }

    private static string Describe(ContentFault f) => $"{f.File}{f.Pointer}: {f.Code}: {f.Message}";

    private sealed record Read(QuestDefinition? Definition, List<ContentFault> Faults, bool Off);

    private static async Task<Dictionary<string, Read>> ReadDefinitionsAsync(IFileProvider files, string path, CancellationToken token)
    {
        var result = new Dictionary<string, Read>(StringComparer.Ordinal);
        var folder = files.GetDirectoryContents(path);
        if (!folder.Exists) return result;
        foreach (var info in folder.Where(f => !f.IsDirectory && f.Name.EndsWith(DefinitionSuffix, StringComparison.Ordinal)).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            var faults = new List<ContentFault>();
            var label = $"{path}/{info.Name}";
            byte[] bytes;
            try
            {
                await using var stream = info.CreateReadStream();
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory, token);
                bytes = memory.ToArray();
            }
            catch (IOException e)
            {
                throw new FatalLoadException($"{label}: the file cannot be read: {e.Message}");
            }

            var definition = QuestDefinitionReader.Read(label, bytes, faults);
            result[info.Name[..^DefinitionSuffix.Length]] = new Read(definition, faults, definition is null && QuestDefinitionReader.SaysDisabled(bytes));
        }

        return result;
    }

    /// <summary>
    /// What a definition needs from this realm, checked once at the first player (the texts, the monsters and the items are read by then): its NPCs and
    /// monsters exist, its items exist and are within the limits, and every text key is in its texts. A fault turns it into the shipped one of the same id if
    /// there is one, otherwise off. Returns why it is off, or null
    /// </summary>
    private string? CheckDefinition(string key, Registered registered)
    {
        var faults = DefinitionFaults(registered.Definition!);
        if (faults.Count == 0) return null;
        _logger.LogError("Quest {Id}: {Source} has faults: {Faults}", registered.Id, registered.Definition!.Source, string.Join("; ", faults.Take(3).Select(Describe)));
        if (registered.Fallback is { } shipped && DefinitionFaults(shipped).Count == 0)
        {
            _quests[key] = registered with { Definition = shipped, Fallback = null };
            _logger.LogError("Quest {Id}: the shipped {Source} runs in its place", registered.Id, shipped.Source);
            return null;
        }

        return $"{registered.Definition.Source} has faults (first: {Describe(faults[0])})";
    }

    private List<ContentFault> DefinitionFaults(QuestDefinition d) => QuestDefinitionChecks.Faults(d,
        _serviceProvider.GetService<QuestTexts>(), _serviceProvider.GetService<IMonsterManager>(), _serviceProvider.GetService<IItemManager>(),
        _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Quests.Limits ?? new QuestLimits());

    private void RegisterDefinition(QuestDefinition definition, QuestDefinition? fallback)
    {
        var key = $"file:{definition.Id}";
        if (_ids.ContainsKey(definition.Id)) throw new InvalidOperationException($"Can't register quest {definition.Source}: the id '{definition.Id}' belongs to another quest");
        _ids[definition.Id] = key;
        _quests[key] = new Registered(null, definition.Id, [], definition, fallback);
        _logger.LogInformation("Registered quest {Id} from {Source} ({Hash})", definition.Id, definition.Source, definition.Hash);
    }
}
