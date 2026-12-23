using Game.Caching;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;

namespace Pallasite.Game;

public class PlayerManager : IPlayerManager
{
    private readonly IDbPlayerRepository _dbPlayerRepository;
    private readonly ICachePlayerRepository _cachePlayerRepository;
    private readonly ILogger<PlayerManager> _logger;
    private readonly IJobManager _jobManager;
    private readonly GameOptions _gameOptions;

    public PlayerManager(IDbPlayerRepository dbPlayerRepository, ICachePlayerRepository cachePlayerRepository,
        ILogger<PlayerManager> logger, IJobManager jobManager, IOptions<GameOptions> gameOptions)
    {
        ArgumentNullException.ThrowIfNull(gameOptions);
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

    public async Task<PlayerData?> CreateAsync(Guid accountId, byte slot, string playerName, EPlayerClassGendered @class,
        byte appearance)
    {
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


        await _dbPlayerRepository.CreateAsync(player);
        await _cachePlayerRepository.CreateAsync(player);

        return player;
    }

    public async Task<bool> DeletePlayerAsync(PlayerData player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!await _dbPlayerRepository.DeletePlayerAsync(player)) return false;
        await _cachePlayerRepository.DeletePlayerAsync(player);
        // the last one: its kingdom stays the account's choice, so the next create needs no new one
        if ((await _dbPlayerRepository.GetPlayersAsync(player.AccountId)).Length == 0)
        {
            await _cachePlayerRepository.SetTempEmpireAsync(player.AccountId, player.Empire);
        }

        return true;
    }

    public async Task SetPlayerEmpireAsync(Guid accountId, uint playerId, EEmpire empire)
    {
        await _dbPlayerRepository.UpdateEmpireAsync(accountId, playerId, empire);
    }
}