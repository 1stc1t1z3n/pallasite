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
            else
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

        // update cache
        await Task.WhenAll(players.Select((x, _) => _cachePlayerRepository.SetPlayerAsync(x)));

        return players;
    }

    public Task<bool> IsNameInUseAsync(string name)
    {
        return _dbPlayerRepository.IsNameInUseAsync(name);
    }

    public async Task<PlayerData> CreateAsync(Guid accountId, string playerName, EPlayerClassGendered @class,
        byte appearance)
    {
        var job = _jobManager.Get(@class);

        if (job is null)
        {
            throw new InvalidOperationException($"Job was not found for class {@class}");
        }

        var existingPlayers = await _dbPlayerRepository.GetPlayersAsync(accountId);

        if (existingPlayers.Length >= PlayerConstants.MAX_PLAYERS_PER_ACCOUNT)
        {
            throw new InvalidOperationException("Already have max allowed players for this account");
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
            if (empireFromCache is null)
            {
                _logger.LogError("No empire has been selected before. This should not happen");
                throw new InvalidOperationException("No empire has been selected before. This should not happen.");
            }

            empire = empireFromCache.Value;
        }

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
            Slot = (byte)existingPlayers.Length,
            BodyPart = appearance
        };

        var start = _gameOptions.NewCharacter;
        var items = new List<StartingItem>();
        if (start.Enabled)
        {
            player.Gold = start.Gold;
            player.AvailableStatusPoints = start.StatusPoints;
            player.AvailableSkillPoints = start.SkillPoints;
            items.AddRange(StartingItems(start, @class));
        }

        // the character and what it starts with are one write: no character without its kit, no kit without its character
        await _dbPlayerRepository.CreateAsync(player, items);
        await _cachePlayerRepository.CreateAsync(player);

        return player;
    }

    private List<StartingItem> StartingItems(NewCharacterOptions start, EPlayerClassGendered @class)
    {
        var items = new List<StartingItem>();
        var taken = new bool[InventoryConstants.DEFAULT_INVENTORY_WIDTH * InventoryConstants.DEFAULT_INVENTORY_HEIGHT]; // the first page
        var worn = (uint)(InventoryConstants.DEFAULT_INVENTORY_WIDTH * InventoryConstants.DEFAULT_INVENTORY_HEIGHT * InventoryConstants.DEFAULT_INVENTORY_PAGES);
        foreach (var item in start.ItemsOf(@class))
        {
            var proto = _itemManager.GetItem(item.Vnum);
            if (proto is null)
            {
                _logger.LogWarning("Game:NewCharacter: item {Vnum} is not in the item table, so a new {Class} does not get it", item.Vnum, NewCharacterOptions.ClassName(@class));
                continue;
            }

            // a worn item sits after the bag's pages, at its slot; the others take the first free cells of the first page (a tall item takes the cells below)
            if (item.Slot is { } slot)
            {
                items.Add(new StartingItem(item.Vnum, 1, (byte)WindowType.INVENTORY, worn + (byte)slot));
                continue;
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
            items.Add(new StartingItem(item.Vnum, item.Count, (byte)WindowType.INVENTORY, (uint)place));
        }

        return items;
    }

    public async Task<bool> DeletePlayerAsync(PlayerData player)
    {
        if (!await _dbPlayerRepository.DeletePlayerAsync(player)) return false;
        await _cachePlayerRepository.DeletePlayerAsync(player);
        return true;
    }

    public async Task SetPlayerEmpireAsync(Guid accountId, uint playerId, EEmpire empire)
    {
        await _dbPlayerRepository.UpdateEmpireAsync(accountId, playerId, empire);
    }
}