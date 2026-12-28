using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Extensions;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("phase_select", "Go back to character selection")]
[CommandNoPermission]
public class PhaseSelectCommand : ICommandHandler
{
    private readonly IWorld _world;
    private readonly IServiceScopeFactory _scopes; // not the scope of the command: it is gone when the wait ends

    public PhaseSelectCommand(IWorld world, IServiceScopeFactory scopes)
    {
        _world = world;
        _scopes = scopes;
    }

    public Task ExecuteAsync(CommandContext context)
    {
        if (context.Player.Connection.AccountId is null) return Task.CompletedTask;

        context.Player.SendText(Texts.Commands.ToCharacterSelect);

        return context.Player is PlayerEntity player
            ? player.AskToLeaveAsync(() => SelectAsync(player))
            : SelectAsync(context.Player);
    }

    private async Task SelectAsync(IPlayerEntity player)
    {
        if (player.Connection.AccountId is not { } account) return;

        await _world.DespawnPlayerAsync(player);
        player.Connection.SetPhase(EPhase.SELECT);

        var characters = new Characters();
        await using var scope = _scopes.CreateAsyncScope();
        var playerManager = scope.ServiceProvider.GetRequiredService<IPlayerManager>();
        var guildManager = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        var charactersFromCacheOrDb = await playerManager.GetPlayersAsync(account);
        foreach (var character in charactersFromCacheOrDb)
        {
            var slot = (int)character.Slot;
            if (slot >= characters.CharacterList.Length)
            {
                // from before the slots were kept: the login logged it already
                continue;
            }

            var host = _world.GetMapHost(character.PositionX, character.PositionY);
            var guild = await guildManager.GetGuildForPlayerAsync(character.Id);

            characters.CharacterList[slot] = character.ToCharacter();
            characters.CharacterList[slot].Ip = BitConverter.ToInt32(host.Ip.GetAddressBytes());
            characters.CharacterList[slot].Port = host.Port;
            characters.GuildIds[slot] = guild?.Id ?? 0;
            characters.GuildNames[slot] = guild?.Name ?? "";
        }

        if (player.Connection is GameConnection listed) (characters.Unknown1, characters.Unknown2) = listed.MarkPair;
        player.Connection.Send(characters);
    }
}
