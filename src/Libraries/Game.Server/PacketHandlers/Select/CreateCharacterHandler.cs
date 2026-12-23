using Pallasite.API.Game.Types;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.PacketHandlers.Select;

[PacketPhase(EPhase.SELECT)]
public class CreateCharacterHandler : IGamePacketHandler<CreateCharacter>
{
    private readonly ILogger<CreateCharacterHandler> _logger;
    private readonly IWorld _world;
    private readonly IPlayerManager _playerManager;

    /// <summary>The error of <see cref="CreateCharacterFailure"/>: the client says the name is taken for 1, that the create failed for 0</summary>
    internal const byte REFUSED = 0, NAME_IN_USE = 1;

    public CreateCharacterHandler(ILogger<CreateCharacterHandler> logger, IWorld world, IPlayerManager playerManager)
    {
        _logger = logger;
        _world = world;
        _playerManager = playerManager;
    }

    public async Task ExecuteAsync(GamePacketContext<CreateCharacter> ctx, CancellationToken token = default)
    {
        _logger.LogDebug("Create character in slot {Slot}", ctx.Packet.Slot);

        var accountId = ctx.Connection.AccountId;
        if (accountId is null)
        {
            ctx.Connection.Send(new CreateCharacterFailure { Error = REFUSED });
            ctx.Connection.Close();
            _logger.LogWarning("Character create received before authorization");
            return;
        }

        // as the original: 2 to 24 ASCII letters and digits (the 25th byte of the field is the terminator)
        if (!Names.IsValid(ctx.Packet.Name, 2, PlayerConstants.PLAYER_NAME_MAX_LENGTH - 1))
        {
            ctx.Connection.Send(new CreateCharacterFailure { Error = REFUSED });
            return;
        }

        if (await _playerManager.IsNameInUseAsync(ctx.Packet.Name))
        {
            ctx.Connection.Send(new CreateCharacterFailure { Error = NAME_IN_USE });
            return;
        }

        PlayerData? player;
        try
        {
            player = await _playerManager.CreateAsync(accountId.Value, ctx.Packet.Slot, ctx.Packet.Name, ctx.Packet.Class,
                ctx.Packet.Appearance);
        }
        catch (NameInUseException)
        {
            // the same answer as the name check: another create took the name in between (the database decided)
            ctx.Connection.Send(new CreateCharacterFailure { Error = NAME_IN_USE });
            return;
        }
        catch (SlotInUseException)
        {
            ctx.Connection.Send(new CreateCharacterFailure { Error = REFUSED });
            return;
        }

        if (player is null)
        {
            // a slot that is not free or not the account's, or no kingdom chosen yet
            ctx.Connection.Send(new CreateCharacterFailure { Error = REFUSED });
            return;
        }

        // Query responsible host for the map
        var host = _world.GetMapHost(player.PositionX, player.PositionY);

        // Send success response
        var character = player.ToCharacter();
        character.Ip = BitConverter.ToInt32(host.Ip.GetAddressBytes());
        character.Port = host.Port;
        ctx.Connection.Send(new CreateCharacterSuccess { Slot = player.Slot, Character = character });
    }
}