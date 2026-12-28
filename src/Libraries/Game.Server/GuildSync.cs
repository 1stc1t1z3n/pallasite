using Pallasite.Game.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;

namespace Pallasite.Game;

/// <summary>What the guild handlers tell the other processes (see <see cref="GuildSync"/>)</summary>
public interface IGuildSync
{
    /// <summary>A guild was removed: every member of it is refreshed on the other processes; the caller refreshes its own</summary>
    Task AnnounceRemovedAsync(uint guildId);

    /// <summary>Something changed for a member (<paramref name="playerId"/>, a character id) or for all of the guild (0)</summary>
    Task AnnounceChangedAsync(uint guildId, uint playerId);

    /// <summary>
    /// A member was expelled (<paramref name="playerId"/>, a character id): on the process where the player is, the player is told
    /// of the expulsion and refreshed. An implementation that does not know it only refreshes the player.
    /// </summary>
    Task AnnounceExpelledAsync(uint guildId, uint playerId, string guildName) => AnnounceChangedAsync(guildId, playerId);
}

/// <summary>
/// What a guild does to other processes. A guild that is removed (disbanded by its leader or deleted by staff), a
/// member whose leader state changes and the permissions of a rank are announced through the shared cache, and each
/// process refreshes its own members from the database, so nobody keeps a guild or rights that are gone until the next
/// login. A lost message is covered by <c>IsStillMemberAsync</c>, which the guild actions ask. At start it also deletes the guilds a crash left with no member.
/// </summary>
internal sealed class GuildSync(ICacheManager cache, IServiceScopeFactory scopes, ILogger<GuildSync> logger,
    SimulationThread? simulation = null, IWorld? world = null, IOptions<GameOptions>? options = null) : IGuildSync, ILoadable
{
    private const string Channel = GuildChangedMessage.Channel;
    private readonly Guid _id = Guid.NewGuid();

    /// <summary>A guild changed, here or on another process (guild land reads the owners again)</summary>
    public event Action<uint>? GuildChanged;

    public async Task LoadAsync(CancellationToken token = default)
    {
        var subscriber = cache.Shared.Subscribe();
        subscriber.Register<GuildChangedMessage>(Channel, OnMessage);
        subscriber.Listen();
        try
        {
            using var scope = scopes.CreateScope();
            if (scope.ServiceProvider.GetService<IGuildManager>() is GuildManager manager)
                await manager.PurgeEmptyGuildsAsync(token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The guilds with no member were not cleaned at start: the next reservation does it");
        }
    }

    /// <inheritdoc />
    public async Task AnnounceRemovedAsync(uint guildId) => await AnnounceChangedAsync(guildId, 0);

    /// <inheritdoc />
    public async Task AnnounceChangedAsync(uint guildId, uint playerId)
    {
        GuildChanged?.Invoke(guildId);
        await cache.Shared.PublishAsync(Channel, new GuildChangedMessage { OwnerCore = _id, GuildId = guildId, PlayerId = playerId });
    }

    /// <inheritdoc />
    public async Task AnnounceExpelledAsync(uint guildId, uint playerId, string guildName) =>
        await cache.Shared.PublishAsync(Channel, new GuildChangedMessage { OwnerCore = _id, GuildId = guildId, PlayerId = playerId, ExpelledFrom = guildName });

    private void OnMessage(GuildChangedMessage message)
    {
        if (message.OwnerCore == _id || world is null) return;
        var withdrawDays = options?.Value.Guild.WithdrawDelayDays ?? 1;
        void Refresh()
        {
            GuildChanged?.Invoke(message.GuildId);
            var members = message.PlayerId == 0
                ? world.GetGuildMembers(message.GuildId).ToList()
                : world.GetPlayerByPid(message.PlayerId) is { } one ? [one] : new List<IPlayerEntity>();
            foreach (var member in members)
            {
                if (message.ExpelledFrom is { } guildName && message.PlayerId != 0)
                    member.SendText(Texts.Guild.Expelled, guildName, withdrawDays);
                _ = RefreshAsync(member);
            }
        }

        if (simulation is { } sim && !sim.IsCurrent) sim.Posted.Enqueue(Refresh);
        else Refresh();
    }

    private async Task RefreshAsync(IPlayerEntity member)
    {
        try
        {
            await member.RefreshGuildAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "A member was not told that the guild is gone");
        }
    }
}
