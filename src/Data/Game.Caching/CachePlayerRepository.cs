using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;

namespace Game.Caching;

public class CachePlayerRepository : ICachePlayerRepository
{
    private readonly IRedisStore _cacheManager;

    public CachePlayerRepository(ICacheManager cacheManager)
    {
        ArgumentNullException.ThrowIfNull(cacheManager);
        _cacheManager = cacheManager.Server;
    }

    public async Task<PlayerData?> GetPlayerAsync(uint playerId)
    {
        var playerKey = $"player:{playerId.ToString()}";
        if (await _cacheManager.ExistsAsync(playerKey) > 0)
        {
            return await _cacheManager.GetAsync<PlayerData>(playerKey);
        }

        return null;
    }

    public async Task<PlayerData?> GetPlayerAsync(Guid accountId, byte slot)
    {
        var key = $"players:{accountId.ToString()}:{slot}";
        return await _cacheManager.GetAsync<PlayerData>(key);
    }

    public async Task SetPlayerAsync(PlayerData player)
    {
        ArgumentNullException.ThrowIfNull(player);
        await _cacheManager.SetAsync($"player:{player.Id.ToString()}", player);
        await _cacheManager.SetAsync($"players:{player.AccountId.ToString()}:{player.Slot}", player);
    }

    public async Task CreateAsync(PlayerData player)
    {
        ArgumentNullException.ThrowIfNull(player);
        // Add player to cache
        await _cacheManager.SetAsync($"player:{player.Id.ToString()}", player);

        await _cacheManager.SetAsync($"players:{player.AccountId.ToString()}:{player.Slot}", player);
    }

    public async Task DeletePlayerAsync(PlayerData player)
    {
        ArgumentNullException.ThrowIfNull(player);
        // Delete player redis data
        var key = $"player:{player.Id.ToString()}";
        await _cacheManager.DelAsync(key);

        var keys = await _cacheManager.KeysAsync($"players:{player.AccountId.ToString()}:*");
        foreach (var accountPlayerKey in keys)
        {
            var accountPlayer = await _cacheManager.GetAsync<PlayerData>(accountPlayerKey);
            if (accountPlayer.Id == player.Id)
            {
                await _cacheManager.DelAsync(accountPlayerKey);
                break;
            }
        }
    }

    public async Task<EEmpire?> GetTempEmpireAsync(Guid accountId) =>
        await GetKeptEmpireAsync(accountId) ?? await _cacheManager.GetAsync<EEmpire?>($"temp:empire-selection:{accountId}") switch
        {
            (EEmpire.SHINSOO or EEmpire.CHUNJO or EEmpire.JINNO) and var chosen => chosen,
            _ => null,
        };

    public async Task SetTempEmpireAsync(Guid accountId, EEmpire empire)
    {
        await _cacheManager.SetAsync($"temp:empire-selection:{accountId}", empire);
    }

    public async Task KeepTempEmpireAsync(Guid accountId, EEmpire empire)
    {
        await _cacheManager.SetAsync($"temp:empire-kept:{accountId}", empire);
    }

    public async Task<EEmpire?> GetKeptEmpireAsync(Guid accountId) =>
        await _cacheManager.GetAsync<EEmpire?>($"temp:empire-kept:{accountId}") is (EEmpire.SHINSOO or EEmpire.CHUNJO or EEmpire.JINNO) and var kept
            ? kept
            : null;
}