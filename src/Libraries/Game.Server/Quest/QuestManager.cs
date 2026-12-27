using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

internal sealed partial class QuestManager : IQuestManager, ILoadable
{
    /// <param name="Id">The stable id the state is saved under; null: the state is not saved</param>
    /// <param name="Definition">A script runs this (<see cref="Scripts.ScriptQuest"/>) instead of a class</param>
    private sealed record Registered(Type? Type, string? Id, string[] Aliases, QuestDefinition? Definition = null);

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<QuestManager> _logger;
    private readonly Dictionary<string, Registered> _quests = new(); // by class name: the key of IPlayerEntity.Quests
    private readonly Dictionary<string, string> _ids = new(); // every id and alias, to the class that owns it

    public QuestManager(IServiceProvider serviceProvider, ILogger<QuestManager> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        // Scan for all available quests
        var assembly = Assembly.GetAssembly(typeof(QuestManager));
        if (assembly is null)
        {
            return;
        }

        foreach (var questType in assembly.GetTypes()
                     .Where(type => type.GetCustomAttribute<QuestAttribute>() is not null))
        {
            try
            {
                RegisterQuest(questType);
            }
            catch (InvalidOperationException e)
            {
                _logger.LogError("{Problem}", e.Message); // one bad quest does not leave the others out
            }
        }

        await LoadDefinitionsAsync(token);
    }

    public void InitializePlayer(IPlayerEntity player) => InitializePlayer(player, null);

    public void InitializePlayer(IPlayerEntity player, IReadOnlyCollection<QuestStateData>? saved)
    {
        ArgumentNullException.ThrowIfNull(player);
        TurnOffWhatCannotRun();

        // One flag budget for all the quests of this player (QuestState.MaxFlagsPerPlayer). Saved states of ids no
        // quest has (a removed quest) are not loaded and not touched: the rows stay for the day it comes back.
        var budget = new QuestFlagBudget();
        (player as PlayerEntity)?.ForgetQuestDrops();
        var rows = new Dictionary<string, QuestStateData>(StringComparer.Ordinal);
        foreach (var row in saved ?? [])
        {
            rows[row.QuestId] = row;
        }

        foreach (var (key, registered) in _quests)
        {
            var state = new QuestState(registered.Id ?? "", budget);
            if (registered.Id is not null)
            {
                LoadState(player, state, registered, rows);
            }

            Quest quest;
            try
            {
                quest = registered.Definition?.Script is { } script
                    ? new Scripts.ScriptQuest(state, player, script) { Complain = what => _logger.LogError("Quest {Id}, {What}", script.Id, what) }
                    : (Quest)ActivatorUtilities.CreateInstance(_serviceProvider, registered.Type!, state, player);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to initialize quest {Id} for {Player}", key, player);
                continue;
            }

            quest.Files = _serviceProvider.GetService<QuestTexts>();
            if (quest.Files is { Names: null } named) named.Names = new GameMarkNames(_serviceProvider.GetService<IItemManager>(), _serviceProvider.GetService<IMonsterManager>());
            quest.Init();
            if (CheckDropsOnce(key, quest)) continue;
            player.Quests[key] = quest;
            if (player is PlayerEntity listener)
            {
                listener.QuestListens |= quest.Listens;
                listener.AddQuestDrops(quest);
            }
        }
    }

    /// <summary>Quests whose drops were looked at (the drops exist only on an instance, so it is the first player's) and the ones left off by them</summary>
    private readonly Dictionary<string, bool> _dropsChecked = new(StringComparer.Ordinal);

    /// <summary>
    /// QM-05: what a quest drops is quest property: it must not be tradable, sellable, storable or fit for a private shop (the flags of its item), or
    /// it is farmed and sold. Checked once per quest, at its first instance, when the items are read. A missing flag is a warning that names the quest,
    /// the item and the flag; with <see cref="QuestOptions.RefuseBadTexts"/> (development) it is an error and the quest is left off. True: off
    /// </summary>
    private bool CheckDropsOnce(string key, Quest quest)
    {
        lock (_dropsChecked)
        {
            if (_dropsChecked.TryGetValue(key, out var off)) return off;
            var strict = _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Quests.RefuseBadTexts == true;
            var items = _serviceProvider.GetService<IItemManager>();
            var problems = 0;
            foreach (var drop in quest.Drops.Where(d => !d.Tradeable))
            {
                var proto = items?.GetItem(drop.Item);
                if (items is null) break;
                if (proto is null)
                {
                    problems++;
                    if (strict) _logger.LogError("Quest {Quest} drops item {Item}, which is not in the items' table", quest.GetType().Name, drop.Item);
                    else _logger.LogWarning("Quest {Quest} drops item {Item}, which is not in the items' table", quest.GetType().Name, drop.Item);
                    continue;
                }

                foreach (var flag in new[] { EAntiFlags.GIVE, EAntiFlags.SELL, EAntiFlags.SAFEBOX, EAntiFlags.MYSHOP })
                {
                    if ((proto.AntiFlags & (uint)flag) != 0) continue;
                    problems++;
                    if (strict) _logger.LogError("Quest {Quest} drops item {Item} that lacks the flag {Flag}: it would be traded, sold or stored", quest.GetType().Name, drop.Item, flag);
                    else _logger.LogWarning("Quest {Quest} drops item {Item} that lacks the flag {Flag}: it would be traded, sold or stored", quest.GetType().Name, drop.Item, flag);
                }
            }

            off = strict && problems > 0;
            if (off) _logger.LogError("Quest {Quest} is off: its drops are not quest property", quest.GetType().Name);
            _dropsChecked[key] = off;
            return off;
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _unknown = new(StringComparer.Ordinal);

    private readonly Lock _checkLock = new();
    private bool _checked;

    /// <summary>
    /// Once, at the first player (the loadables start together, so the texts and the monsters are read by now): a quest that the realm lists in
    /// <c>Game:Quests:Off</c>, whose texts file is missing, or whose NPC is not an NPC of this realm's table, is off, with one line in the log.
    /// It is not registered for any player; the saved state of its players stays
    /// </summary>
    private void TurnOffWhatCannotRun()
    {
        if (Volatile.Read(ref _checked)) return;
        lock (_checkLock)
        {
            if (_checked) return;
            var off = _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Quests.Off ?? [];
            var texts = _serviceProvider.GetService<QuestTexts>();
            var monsters = _serviceProvider.GetService<IMonsterManager>();
            foreach (var (key, registered) in _quests.ToArray())
            {
                var attribute = registered.Type?.GetCustomAttribute<QuestAttribute>();
                var why = registered.Id is { } id && off.Contains(id, StringComparer.Ordinal) ? "the realm lists it in Game:Quests:Off"
                    : attribute is { Texts: true } && registered.Id is { } file && texts is not null && !texts.HasFile(file) ? $"quests/{file}.json is missing"
                    : null;
                if (why is null && monsters is not null)
                {
                    foreach (var npc in attribute?.Npcs ?? [])
                    {
                        if (monsters.GetMonster(npc) is not { Type: EEntityType.NPC })
                        {
                            why = $"NPC {npc} is not in the monsters' table, or is not an NPC";
                            break;
                        }
                    }
                }

                if (why is null) continue;
                // a quest of the server whose texts are not there is a release that does not have its shipped quests: an error, not a line among others
                if (why.EndsWith(" is missing", StringComparison.Ordinal)) _logger.LogError("Quest {Id} is off: {Why}", registered.Id ?? key, why);
                else _logger.LogWarning("Quest {Id} is off: {Why}", registered.Id ?? key, why);
                _quests.Remove(key);
                foreach (var name in _ids.Where(x => x.Value == key).Select(x => x.Key).ToArray()) _ids.Remove(name);
            }

            Volatile.Write(ref _checked, true);
        }
    }

    private void LoadState(IPlayerEntity player, QuestState state, Registered registered,
        Dictionary<string, QuestStateData> rows)
    {
        var id = registered.Id!;
        IReadOnlyList<string>? replaces = registered.Aliases.Length == 0 ? null : registered.Aliases;
        var renamed = false;
        if (!rows.TryGetValue(id, out var data))
        {
            // renamed: what was saved under an older id is this quest's (the first save moves it)
            foreach (var alias in registered.Aliases)
            {
                if (rows.TryGetValue(alias, out data))
                {
                    renamed = true;
                    break;
                }
            }
        }

        if (data is not null)
        {
            var left = state.Load(data.State, data.Flags);
            if (left > 0)
            {
                _logger.LogWarning("Quest {Id} of {Player}: {Left} saved values do not fit the limits and were dropped",
                    id, player, left);
            }

            var script = registered.Definition?.Script;
            if (script is not null) Rename(state, script);

            // a state the script does not know (a step the realm's file dropped): logged once per quest and name, and the quest begins again for him
            if (script is not null && state.Name is not ("" or "done" or "rest") && script.StepNamed(state.Name) is null)
            {
                if (_unknown.TryAdd($"{id}/{state.Name}", true))
                    _logger.LogWarning("Quest {Id} of {Player}: the saved state '{State}' is not a step of {Source}; it is offered to him again from the start, and what was paid to him is not paid again. If the step has a new name, write 'step new_name was old_name' in the script", id, player, state.Name, registered.Definition!.Source);
                BeginAgain(state, script);
            }
        }

        if (player is not PlayerEntity entity)
        {
            return; // not a real player (tests): the state lives in memory
        }

        state.Changed += changed =>
        {
            entity.QuestChanges++;
            entity.SaveQuestState(changed.ToData(replaces));
            entity.SendQuestLetters(changed.QuestId);
        };
        if (renamed)
        {
            entity.SaveQuestState(state.ToData(replaces));
        }
    }

    /// <summary>
    /// As if he had not begun, but for the marks of what was paid, the period it was paid in and, in a quest that repeats, for what it saves from one time to the next. In memory only, until the quest changes for him: if the script is put right before that, he is
    /// back in his step
    /// </summary>
    private static void BeginAgain(QuestState state, Scripts.ScriptDefinition script) =>
        state.TryTransition(state.Name, "", [.. state.Flags.Keys.Where(f => !f.StartsWith("paid_", StringComparison.Ordinal) && !script.Pays.Any(p => p.Mark == f) && f != Scripts.ScriptDefinition.RoundAt && !(script.Repeats && script.Saved.Contains(f))).Select(f => (f, 0))]);

    /// <summary>What a script says was called something else (<c>was</c>) is read under the old name and saved, at the first change, under the new one</summary>
    private static void Rename(QuestState state, Scripts.ScriptDefinition script)
    {
        var flags = script.FlagWas.Where(w => state.GetFlag(w.Key) != 0 && w.Value.Exists(now => !state.HasFlag(now)))
            .SelectMany(w => w.Value.Where(now => !state.HasFlag(now)).Select(now => (now, state.GetFlag(w.Key))).Prepend((w.Key, 0))).ToArray();
        // what was paid under other numbers is marked, and in the same change those numbers go: nothing asks them again
        flags = [.. flags, .. script.PaidWhen.Where(p => !state.HasFlag(p.Mark) && Array.TrueForAll(p.When, x => state.GetFlag(x.Flag) is var held && (x.Above ? held > x.Value : held == x.Value))).Select(p => (p.Mark, 1)),
            .. script.OldFlags.Where(state.HasFlag).Select(f => (f, 0))];
        var name = script.StepWas.GetValueOrDefault(state.Name)?.Find(was => Array.TrueForAll(was.When, x => state.GetFlag(x.Flag) == x.Value))?.Now ?? state.Name;
        if (flags.Length > 0 || name != state.Name) state.TryTransition(state.Name, name, flags);
    }

    /// <summary>Why a dungeon may not ask for this quest to be finished at its entry (<c>entry.needsQuest</c>), or null. Asked at the start, with everything loaded</summary>
    internal string? WhyNeverFinished(string id)
    {
        TurnOffWhatCannotRun();
        if (!_ids.TryGetValue(id, out var key) || _quests[key] is not { } quest || quest.Id != id) return "there is no quest with this id, or it is off";
        return quest.Definition?.Script is { } script && (script.Repeats || script.Rest is not null) ? "it comes again, so it does not stay finished" : null;
    }

    public void RegisterQuest(Type questType)
    {
        ArgumentNullException.ThrowIfNull(questType);
        var key = questType.FullName ?? Guid.NewGuid().ToString();
        var attribute = questType.GetCustomAttribute<QuestAttribute>();
        var id = attribute?.Id;
        string[] aliases = attribute?.Aliases ?? [];
        if (_quests.ContainsKey(key))
        {
            throw new InvalidOperationException($"Can't register quest {questType.FullName}: it is registered already");
        }

        var names = id is null ? [] : new[] { id }.Concat(aliases).ToArray();
        if (names.FirstOrDefault(name => !QuestState.IsValidName(name) || QuestState.IsServerOwn(name)) is { } invalid)
        {
            throw new InvalidOperationException(
                $"Can't register quest {questType.FullName}: '{invalid}' is not a valid quest id (1 to 32 of a-z 0-9 _ ., not starting with _: those are the server's own rows)");
        }

        var taken = names.FirstOrDefault(_ids.ContainsKey);
        if (taken is not null || names.Distinct().Count() != names.Length)
        {
            throw new InvalidOperationException(
                $"Can't register quest {questType.FullName}: the id '{taken ?? id}' belongs to another quest");
        }

        foreach (var name in names)
        {
            _ids[name] = key;
        }

        _logger.LogInformation("Registered quest {Id}", key);
        _quests[key] = new Registered(questType, id, aliases);
    }
}
