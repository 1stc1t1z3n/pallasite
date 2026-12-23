using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Extensions;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Commands;

[Command("phase_select", "Go back to character selection")]
[CommandNoPermission]
public class PhaseSelectCommand : ICommandHandler
{
    private readonly IWorld _world;
    private readonly IServiceProvider _serviceProvider;

    public PhaseSelectCommand(IWorld world, IServiceProvider serviceProvider)
    {
        _world = world;
        _serviceProvider = serviceProvider;
    }

    public async Task ExecuteAsync(CommandContext context)
    {
        if (context.Player.Connection.AccountId is null) return;

        context.Player.SendText(Texts.Commands.ToCharacterSelect);

        // todo implement wait

        await _world.DespawnPlayerAsync(context.Player);
        context.Player.Connection.SetPhase(EPhase.SELECT);

        var characters = new Characters();
        await using var scope = _serviceProvider.CreateAsyncScope();
        var playerManager = scope.ServiceProvider.GetRequiredService<IPlayerManager>();
        var guildManager = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        var charactersFromCacheOrDb = await playerManager.GetPlayersAsync(context.Player.Connection.AccountId.Value);
        foreach (var player in charactersFromCacheOrDb)
        {
            var slot = (int)player.Slot;
            if (slot >= characters.CharacterList.Length)
            {
                // from before the slots were kept: the login logged it already
                continue;
            }

            var host = _world.GetMapHost(player.PositionX, player.PositionY);
            var guild = await guildManager.GetGuildForPlayerAsync(player.Id);

            characters.CharacterList[slot] = player.ToCharacter();
            characters.CharacterList[slot].Ip = BitConverter.ToInt32(host.Ip.GetAddressBytes());
            characters.CharacterList[slot].Port = host.Port;
            characters.GuildIds[slot] = guild?.Id ?? 0;
            characters.GuildNames[slot] = guild?.Name ?? "";
        }

        context.Player.Connection.Send(characters);
    }
}