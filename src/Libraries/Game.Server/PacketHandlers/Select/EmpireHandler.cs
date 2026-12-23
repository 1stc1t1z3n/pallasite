using Pallasite.API.Game.Types;
using Game.Caching;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;

namespace Pallasite.Game.PacketHandlers.Select;

[PacketPhase(EPhase.SELECT)]
internal class EmpireHandler : IGamePacketHandler<Empire>
{
    private readonly ILogger<EmpireHandler> _logger;
    private readonly IPlayerManager _playerManager;
    private readonly ICachePlayerRepository _playerCache;

    public EmpireHandler(ILogger<EmpireHandler> logger, IPlayerManager playerManager, ICachePlayerRepository playerCache)
    {
        _logger = logger;
        _playerManager = playerManager;
        _playerCache = playerCache;
    }

    public async Task ExecuteAsync(GamePacketContext<Empire> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.AccountId is not { } accountId) return;
        if (ctx.Packet.EmpireId is not (EEmpire.SHINSOO or EEmpire.CHUNJO or EEmpire.JINNO))
        {
            _logger.LogWarning("Unexpected empire choice {Empire}", ctx.Packet.EmpireId);
            return;
        }

        // the kingdom is chosen before the first character, and is that of every character after it: asked of the database
        if ((await _playerManager.GetPlayersAsync(accountId)).Length > 0)
        {
            _logger.LogWarning("Account {AccountId} chose a kingdom while it has characters: ignored", accountId);
            return;
        }

        // before the first character the choice may change as often as he likes; the kingdom kept from the last character deleted stays (in
        // the cache only: a restart of the cache forgets it, and the account chooses again)
        if (await _playerCache.GetKeptEmpireAsync(accountId) is not null)
        {
            _logger.LogWarning("Account {AccountId} chose a kingdom after its last character was deleted: ignored", accountId);
            return;
        }

        _logger.LogInformation("Empire selected: {Empire}", ctx.Packet.EmpireId);
        await _playerCache.SetTempEmpireAsync(accountId, ctx.Packet.EmpireId);
    }
}