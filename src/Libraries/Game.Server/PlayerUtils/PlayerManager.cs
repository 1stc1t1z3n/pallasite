using Game.Caching;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game;

public class PlayerManager : IPlayerManager
{
    private readonly IDbPlayerRepository _dbPlayerRepository;
    private readonly ICachePlayerRepository _cachePlayerRepository;
    private readonly ILogger<PlayerManager> _logger;
    private readonly IJobManager _jobManager;
    private readonly GameOptions _gameOptions;
    private readonly IItemManager _itemManager;

    public PlayerManager(IDbPlayerRepository dbPlayerRepository, ICachePlayerRepository cachePlayerRepository,
        ILogger<PlayerManager> logger, IJobManager jobManager, IOptions<GameOptions> gameOptions, IItemManager itemManager)
    {
        ArgumentNullException.ThrowIfNull(gameOptions);
        _itemManager = itemManager;
        _dbPlayerRepository = dbPlayerRepository;
        _cachePlayerRepository = cachePlayerRepository;
        _logger = logger;
        _jobManager = jobManager;
        _gameOptions = gameOptions.Value;
    }

    /// <summary>
    /// Character select: always from the database (after the write-behind queue), never the cache, so a cache
    /// behind or ahead of the database brings no rollback and no dupe (ADR-003)
    /// </summary>
    public async Task<PlayerData?> GetPlayerAsync(Guid accountId, byte slot)
    {
        var players = await _dbPlayerRepository.GetPlayersAsync(accountId);
        var player = players.FirstOrDefault(p => p.Slot == slot);
        if (player is null)
        {
            _logger.LogWarning("Could not find player for account {AccountId} at slot {Slot}", accountId, slot);
            return null;
        }

        if (!CanBeLoaded(player)) return null;

        await _cachePlayerRepository.SetPlayerAsync(player);
        return player;
    }

    public async Task<PlayerData?> GetPlayerAsync(uint playerId)
    {
        var cachedPlayer = await _cachePlayerRepository.GetPlayerAsync(playerId);
        if (cachedPlayer is null)
        {
            var player = await _dbPlayerRepository.GetPlayerAsync(playerId);
            if (player is null)
            {
                _logger.LogWarning("Could not find player with ID {PlayerId}", playerId);
            }
            else if (CanBeLoaded(player))
            {
                await _cachePlayerRepository.SetPlayerAsync(player);
                return player;
            }
        }

        return cachedPlayer;
    }

    public Task<long> BeginSessionAsync(uint playerId) => _dbPlayerRepository.BeginSessionAsync(playerId);

    public async Task SetPlayerAsync(PlayerData data)
    {
        // The write-behind queue updates the cache after the commit (ADR-003), so the cache is never ahead of
        // the database, also for a change the database refused
        await _dbPlayerRepository.SetPlayerAsync(data);
    }

    public async Task<PlayerData[]> GetPlayersAsync(Guid accountId)
    {
        // get players always from db not from cache

        var players = await _dbPlayerRepository.GetPlayersAsync(accountId);
        players = Array.FindAll(players, CanBeLoaded);

        // update cache
        await Task.WhenAll(players.Select((x, _) => _cachePlayerRepository.SetPlayerAsync(x)));

        return players;
    }

    /// <summary>
    /// The stored look is read as a class all over the game, the tick included, and one that is no look throws there: a
    /// damaged row is not loaded. Creation reads the repository itself, so the slot of such a row stays taken.
    /// </summary>
    private bool CanBeLoaded(PlayerData player)
    {
        if (Enum.IsDefined(player.PlayerClass)) return true;
        _logger.LogWarning("Character {PlayerId} is not loaded: its stored look {Look} is no look", player.Id, (byte)player.PlayerClass);
        return false;
    }

    public Task<bool> IsNameInUseAsync(string name)
    {
        return _dbPlayerRepository.IsNameInUseAsync(name);
    }

    public async Task<PlayerData?> CreateAsync(Guid accountId, byte slot, string playerName, EPlayerClassGendered @class,
        byte appearance)
    {
        if (@class.GetClass() == EPlayerClass.LYCAN && !_gameOptions.Lycan.Enabled)
        {
            _logger.LogInformation("Account {AccountId} asked to create a Lycan, which is off", accountId);
            return null;
        }

        var job = _jobManager.Get(@class);

        if (job is null)
        {
            throw new InvalidOperationException($"Job was not found for class {@class}");
        }

        var existingPlayers = await _dbPlayerRepository.GetPlayersAsync(accountId);

        var shape = appearance == 1 ? (byte)1 : (byte)0; // the client has two shapes
        if (slot >= PlayerConstants.MAX_PLAYERS_PER_ACCOUNT || existingPlayers.Any(p => p.Slot == slot))
        {
            _logger.LogInformation("Account {AccountId} asked to create in slot {Slot}, which is not free", accountId, slot);
            return null;
        }

        EEmpire empire;
        if (existingPlayers.Length > 0)
        {
            // reuse empire from first character
            empire = existingPlayers[0].Empire;
        }
        else
        {
            var empireFromCache = await _cachePlayerRepository.GetTempEmpireAsync(accountId);
            if (empireFromCache is not (EEmpire.SHINSOO or EEmpire.CHUNJO or EEmpire.JINNO))
            {
                _logger.LogInformation("Account {AccountId} asked to create a character before it chose a kingdom", accountId);
                return null;
            }

            empire = empireFromCache.Value;
        }

        // after the slot and the kingdom: who could not create learns nothing of the names
        if (await _dbPlayerRepository.IsNameInUseAsync(playerName)) throw new NameInUseException($"The name {playerName} is in use");

        // Create player data
        var player = new PlayerData
        {
            Id = 0,
            AccountId = accountId,
            Name = playerName,
            PlayerClass = @class,
            PositionX = (int)_gameOptions.Empire[empire].X,
            PositionY = (int)_gameOptions.Empire[empire].Y,
            St = job.St,
            Iq = job.Iq,
            Dx = job.Dx,
            Ht = job.Ht,
            // full: the maximum of the class at level 1, with no equipment (PlayerEntity.RecalculateMaxHpSp)
            Health = job.StartHp + job.HpPerHt * job.Ht,
            Mana = job.StartSp + job.SpPerIq * job.Iq,
            Empire = empire,
            Slot = slot,
            Shape = shape,
            BodyPart = shape
        };

        var start = _gameOptions.NewCharacter;
        var items = new List<StartingItem>();
        if (start.Enabled)
        {
            player.Gold = start.Gold;
            player.AvailableStatusPoints = start.StatusPoints;
            player.AvailableSkillPoints = start.SkillPoints;
            items.AddRange(StartingItems(start, @class, job));
            // the character list shows the armour that is worn from the start, as the first entry into the game would set it
            if (items.FirstOrDefault(i => i.Position == WornBase + (byte)EquipmentSlot.BODY) is { } body) player.BodyPart = body.ItemId;
        }

        // the character and what it starts with are one write: no character without its kit, no kit without its character
        await _dbPlayerRepository.CreateAsync(player, items);
        await _cachePlayerRepository.CreateAsync(player);

        return player;
    }

    private const uint WornBase = (uint)(InventoryConstants.DEFAULT_INVENTORY_WIDTH * InventoryConstants.DEFAULT_INVENTORY_HEIGHT * InventoryConstants.DEFAULT_INVENTORY_PAGES);

    private List<StartingItem> StartingItems(NewCharacterOptions start, EPlayerClassGendered @class, Job job)
    {
        var items = new List<StartingItem>();
        var taken = new bool[InventoryConstants.DEFAULT_INVENTORY_WIDTH * InventoryConstants.DEFAULT_INVENTORY_HEIGHT]; // the first page
        var equipment = new Equipment(0, WornBase);
        foreach (var item in start.ItemsOf(@class))
        {
            var proto = _itemManager.GetItem(item.Vnum);
            if (proto is null)
            {
                _logger.LogWarning("Game:NewCharacter: item {Vnum} is not in the item table, so a new {Class} does not get it", item.Vnum, NewCharacterOptions.ClassName(@class));
                continue;
            }

            // a worn item sits after the bag's pages, at its slot; the others take the first free cells of the first page (a tall item takes the cells below)
            var count = item.Count;
            if (count > 1 && (proto.Flags & Inventory.StackableFlag) == 0)
            {
                _logger.LogWarning("Game:NewCharacter: item {Vnum} does not stack, so a new {Class} gets 1 and not {Count}", item.Vnum, NewCharacterOptions.ClassName(@class), count);
                count = 1;
            }

            if (item.Slot is { } slot)
            {
                // the same rule as wearing it in the game: what does not fit its place goes to the bag
                // and at level 1, with the stats of the class: a kit that the character cannot wear is a mistake of the realm
                if (equipment.IsSuitable(_itemManager, new ItemInstance { ItemId = item.Vnum, Count = 1 }, (ushort)(WornBase + (byte)slot)) &&
                    proto.Limits.All(l => ((ELimitType)l.Type switch
                    {
                        ELimitType.LEVEL => 1u,
                        ELimitType.STR => job.St,
                        ELimitType.DEX => job.Dx,
                        ELimitType.INT => job.Iq,
                        ELimitType.CON => job.Ht,
                        _ => uint.MaxValue,
                    }) >= l.Value))
                {
                    items.Add(new StartingItem(item.Vnum, 1, (byte)WindowType.INVENTORY, WornBase + (byte)slot));
                    continue;
                }

                _logger.LogWarning("Game:NewCharacter: item {Vnum} does not fit the slot {Slot} (its place, its level or its stats), so a new {Class} gets it in the bag", item.Vnum, slot, NewCharacterOptions.ClassName(@class));
                count = 1;
            }

            var width = InventoryConstants.DEFAULT_INVENTORY_WIDTH;
            var height = Math.Max((int)proto.Size, 1);
            var place = Enumerable.Range(0, taken.Length).FirstOrDefault(p => p + (height - 1) * width < taken.Length &&
                                                                              Enumerable.Range(0, height).All(r => !taken[p + r * width]), -1);
            if (place < 0)
            {
                _logger.LogWarning("Game:NewCharacter: no room in the bag for item {Vnum} of a new {Class}", item.Vnum, NewCharacterOptions.ClassName(@class));
                continue;
            }

            for (var r = 0; r < height; r++) taken[place + r * width] = true;
            items.Add(new StartingItem(item.Vnum, count, (byte)WindowType.INVENTORY, (uint)place, item.Bound));
        }

        // a weapon that is made with average and skill damage has them in a kit too
        for (var i = 0; i < items.Count; i++)
        {
            if (ItemBonuses.HasDamagePair(items[i].ItemId)) items[i] = items[i] with { Attributes = ItemBonuses.New(_itemManager, items[i].ItemId).Attributes };
        }

        return items;
    }

    public async Task<bool> DeletePlayerAsync(PlayerData player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!await _dbPlayerRepository.DeletePlayerAsync(player)) return false;
        await _cachePlayerRepository.DeletePlayerAsync(player);
        // the last one: its kingdom stays the account's choice, so the next create needs no new one
        if ((await _dbPlayerRepository.GetPlayersAsync(player.AccountId)).Length == 0)
        {
            await _cachePlayerRepository.KeepTempEmpireAsync(player.AccountId, player.Empire);
        }

        return true;
    }

    public async Task SetPlayerEmpireAsync(Guid accountId, uint playerId, EEmpire empire)
    {
        await _dbPlayerRepository.UpdateEmpireAsync(accountId, playerId, empire);
    }
}