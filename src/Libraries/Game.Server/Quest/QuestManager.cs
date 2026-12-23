using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

internal sealed class QuestManager : IQuestManager, ILoadable
{
    /// <param name="Id">The stable id the state is saved under; null: the state is not saved</param>
    private sealed record Registered(Type Type, string? Id, string[] Aliases);

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<QuestManager> _logger;
    private readonly Dictionary<string, Registered> _quests = new(); // by class name: the key of IPlayerEntity.Quests
    private readonly Dictionary<string, string> _ids = new(); // every id and alias, to the class that owns it

    public QuestManager(IServiceProvider serviceProvider, ILogger<QuestManager> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public Task LoadAsync(CancellationToken token = default)
    {
        // Scan for all available quests
        var assembly = Assembly.GetAssembly(typeof(QuestManager));
        if (assembly is null)
        {
            return Task.CompletedTask;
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

        return Task.CompletedTask;
    }

    public void InitializePlayer(IPlayerEntity player) => InitializePlayer(player, null);

    public void InitializePlayer(IPlayerEntity player, IReadOnlyCollection<QuestStateData>? saved)
    {
        ArgumentNullException.ThrowIfNull(player);

        // One flag budget for all the quests of this player (QuestState.MaxFlagsPerPlayer). Saved states of ids no
        // quest has (a removed quest) are not loaded and not touched: the rows stay for the day it comes back.
        var budget = new QuestFlagBudget();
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
                quest = (Quest)ActivatorUtilities.CreateInstance(_serviceProvider, registered.Type, state, player);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to initialize quest {Id} for {Player}", key, player);
                continue;
            }

            quest.Files = _serviceProvider.GetService<QuestTexts>();
            quest.Init();
            if (CheckDropsOnce(key, quest)) continue;
            player.Quests[key] = quest;
            if (player is PlayerEntity listener)
            {
                listener.QuestListens |= quest.Listens;
                listener.HasQuestDrops |= quest.Drops.Count > 0;
            }
        }
    }

    /// <summary>Quests whose drops were looked at (the drops exist only on an instance, so it is the first player's) and the ones left off by them</summary>
    private readonly Dictionary<string, bool> _dropsChecked = new(StringComparer.Ordinal);

    /// <summary>
    /// QM-05: what a quest drops is quest property: it must not be tradable, sellable, storable or fit for a private shop (the flags of its item), or
    /// it is farmed and sold. Checked once per quest, at its first instance, when the items are read. A missing flag is a warning that names the quest,
    /// the item and the flag; with <see cref="QuestOptions.StrictTexts"/> (development) it is an error and the quest is left off. True: off
    /// </summary>
    private bool CheckDropsOnce(string key, Quest quest)
    {
        lock (_dropsChecked)
        {
            if (_dropsChecked.TryGetValue(key, out var off)) return off;
            var strict = _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Quests.StrictTexts == true;
            var items = _serviceProvider.GetService<IItemManager>();
            var problems = 0;
            foreach (var drop in quest.Drops)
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
        }

        if (player is not PlayerEntity entity)
        {
            return; // not a real player (tests): the state lives in memory
        }

        state.Changed += changed => entity.SaveQuestState(changed.ToData(replaces));
        if (renamed)
        {
            entity.SaveQuestState(state.ToData(replaces));
        }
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
        if (names.FirstOrDefault(name => !QuestState.IsValidName(name)) is { } invalid)
        {
            throw new InvalidOperationException(
                $"Can't register quest {questType.FullName}: '{invalid}' is not a valid quest id (1 to 32 of a-z 0-9 _ .)");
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
