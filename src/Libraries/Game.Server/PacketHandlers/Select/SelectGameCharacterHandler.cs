using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Core.Networking;
using Pallasite.Extensions;

namespace Pallasite.Game.PacketHandlers.Select;

[PacketPhase(EPhase.SELECT)]
public class SelectGameCharacterHandler : IGamePacketHandler<SelectCharacter>
{
    private readonly ILogger<SelectGameCharacterHandler> _logger;
    private readonly IPlayerManager _playerManager;
    private readonly IPlayerFactory _playerFactory;
    private readonly IWorld _world;

    // One selection of a character at a time in this core (a few characters share a gate): a selection of the same
    // account's older connection that is still waiting for the database cannot take a number after the newer one
    internal static readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public SelectGameCharacterHandler(ILogger<SelectGameCharacterHandler> logger,
        IPlayerManager playerManager, IPlayerFactory playerFactory, IWorld world)
    {
        _logger = logger;
        _playerManager = playerManager;
        _playerFactory = playerFactory;
        _world = world;
    }

    public async Task ExecuteAsync(GamePacketContext<SelectCharacter> ctx, CancellationToken token = default)
    {
        _logger.LogDebug("Selected character in slot {Slot}", ctx.Packet.Slot);
        if (ctx.Connection.AccountId is null)
        {
            // We didn't received any login before
            ctx.Connection.Close();
            _logger.LogWarning("Character select received before authorization");
            return;
        }

        var accountId = ctx.Connection.AccountId.Value;

        // Let the client load the game
        ctx.Connection.SetPhase(EPhase.LOADING);

        // Load player: the character is found, this selection takes its next session number (the queue is flushed
        // first, so what the session that leaves queued is written with its own number), and only then the character
        // is read, and its items, affects, skills and bar after it: nothing is read before the number that guards it
        var found = await _playerManager.GetPlayerAsync(accountId, ctx.Packet.Slot);
        if (found is null)
        {
            // an empty slot, or not one of the account's: there is nothing to enter
            _logger.LogWarning("Account {AccountId} selected slot {Slot}, which has no character", accountId, ctx.Packet.Slot);
            ctx.Connection.Close();
            return;
        }

        if (found.MustChangeName)
        {
            // the client asks the new name at the character screen instead of selecting: nothing enters before it
            _logger.LogInformation("Character {PlayerId} needs a new name: selection refused", found.Id);
            ctx.Connection.Close();
            return;
        }

        var gate = Gates[found.Id % Gates.Length];
        await gate.WaitAsync(token);
        try
        {
            if (ctx.Connection is Connection { IsClosed: true })
            {
                return; // closed while it waited (a login of the account closed it): it takes no number
            }

            if (_world.GetPlayerByPid(found.Id) is not null)
            {
                // Still in the world of this core (S1-64: the world refuses a second entity anyway): taking the next
                // number now would make the session that is playing the one that is behind, and its save would be refused
                _logger.LogWarning("Character {PlayerId} is already in the game: selection refused", found.Id);
                ctx.Connection.Close();
                return;
            }

            var session = await _playerManager.BeginSessionAsync(found.Id);
            var player = await _playerManager.GetPlayerAsync(accountId, ctx.Packet.Slot);
            if (player is null || player.Id != found.Id)
            {
                // deleted in between (another connection of the account): not another character in its place
                ctx.Connection.Close();
                return;
            }

            var entity = await _playerFactory.CreatePlayerAsync(ctx.Connection, player, session);

            if (ctx.Connection is GameConnection { WarpArrival: { Invisible: true } watching } && watching.Character == player.Id)
                (entity as Pallasite.Game.World.Entities.PlayerEntity)?.ArriveWatching();
            ctx.Connection.Player = entity;
            // The close that ran while this selection waited found no player to free: this one is no one's now
            Interlocked.MemoryBarrier();
            if (ctx.Connection is Connection { IsClosed: true })
            {
                (entity as IDisposable)?.Dispose();
                return;
            }

            // a character with a place on a copy is told it stands at the entry: the row has the exit
            if (_world is Pallasite.Game.World.World real && entity is Pallasite.Game.World.Entities.PlayerEntity placed)
            {
                await real.PutAtTheEntryAsync(placed);
            }

            // Send information about the player to the client
            entity.SendBasicData();
            entity.SendPoints();
            entity.QuickSlotBar.Send();
        }
        finally
        {
            gate.Release();
        }
    }
}