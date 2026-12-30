using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Caching;
using Pallasite.Core.Networking;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Select;

/// <summary>The new name of a marked character, given at the character screen. The answers to a refusal are those of a create</summary>
[PacketPhase(EPhase.SELECT)]
public class ChangeNameHandler : IGamePacketHandler<ChangeNameRequest>
{
    private const int AttemptsPerMinute = 5;

    private readonly ICacheManager _cache;
    private readonly TimeProvider _time;
    private readonly ILogger<ChangeNameHandler> _logger;
    private readonly IWorld _world;
    private readonly IPlayerManager _playerManager;
    private readonly IDbPlayerRepository _players;
    private readonly IServiceProvider _services;
    private readonly NameChangeOptions _options;

    public ChangeNameHandler(ILogger<ChangeNameHandler> logger, IWorld world, IPlayerManager playerManager,
        IDbPlayerRepository players, IServiceProvider services, IOptions<GameOptions> options, ICacheManager cache, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        _logger = logger;
        _world = world;
        _playerManager = playerManager;
        _players = players;
        _services = services;
        _cache = cache;
        _time = time;
        _options = options.Value.NameChange;
    }

    public async Task ExecuteAsync(GamePacketContext<ChangeNameRequest> ctx, CancellationToken token = default)
    {
        var accountId = ctx.Connection.AccountId;
        if (accountId is null)
        {
            ctx.Connection.Close();
            return;
        }

        var name = ctx.Packet.Name;
        var found = await _playerManager.GetPlayerAsync(accountId.Value, ctx.Packet.Index);
        if (found is not { MustChangeName: true } || !Names.IsValid(name, 2, PlayerConstants.PLAYER_NAME_MAX_LENGTH - 1))
        {
            Refuse(ctx.Connection, CreateCharacterHandler.REFUSED);
            return;
        }

        // each attempt flushes the queue and opens a transaction: a few a minute, counted by character and across the processes
        if (await CountWindow.CountAsync(_cache.Shared, $"name-change:{found.Id}", TimeSpan.FromMinutes(1), _time.GetUtcNow()) > AttemptsPerMinute)
        {
            Refuse(ctx.Connection, CreateCharacterHandler.REFUSED);
            return;
        }

        RenamedPlayer? renamed;
        // the gate of the selection of this character: it cannot enter the game while it is renamed
        var gate = SelectGameCharacterHandler.Gates[found.Id % SelectGameCharacterHandler.Gates.Length];
        await gate.WaitAsync(token);
        try
        {
            renamed = _world.GetPlayerByPid(found.Id) is null
                ? await _players.RenameAsync(found.Id, name, TimeSpan.FromDays(_options.Days))
                : null;
            if (renamed is not null) await _playerManager.GetPlayerAsync(accountId.Value, ctx.Packet.Index); // the cached copy
        }
        catch (NameInUseException)
        {
            Refuse(ctx.Connection, CreateCharacterHandler.NAME_IN_USE);
            return;
        }
        finally
        {
            gate.Release();
        }

        if (renamed is null)
        {
            Refuse(ctx.Connection, CreateCharacterHandler.REFUSED);
            return;
        }

        _logger.LogInformation("Character {PlayerId} of account {AccountId} changed its name from {OldName} to {PlayerName}",
            found.Id, accountId, renamed.OldName, name);
        await TellAsync(found.Id, name, renamed);
        ctx.Connection.Send(new ChangeNameSuccess { Id = found.Id, Name = name });
    }

    private static void Refuse(IGameConnection connection, byte error) =>
        connection.Send(new CreateCharacterFailure { Error = error });

    /// <summary>Who is in the game and keeps the old name in memory: friends, guild, spouse and the market's copy</summary>
    private async Task TellAsync(uint id, string name, RenamedPlayer renamed)
    {
        _services.GetService<Market.MarketIndex>()?.Changed();
        if (_services.GetService<Friends.FriendsManager>() is { } friends) await friends.RenamedAsync(id, renamed.OldName);
        if (_services.GetService<SimulationThread>() is { } simulation)
        {
            await simulation.RunAsync(() =>
            {
                // ponytail: the pair of a partner on another process keeps the old name until he logs in again
                foreach (var other in _world.GetPlayers())
                {
                    if (other is PlayerEntity { Marriage: { } view } && view.PartnerId == id) view.PartnerName = name;
                }

                if (renamed.GuildId is { } guild)
                {
                    foreach (var member in _world.GetGuildMembers(guild).ToList()) GameEventManager.RunWithoutWaiting(member.RefreshGuildAsync(), _logger);
                }

                return Task.CompletedTask;
            });
        }

        if (renamed.GuildId is { } id2 && _services.GetService<IGuildSync>() is { } sync) await sync.AnnounceChangedAsync(id2, 0);
    }
}
