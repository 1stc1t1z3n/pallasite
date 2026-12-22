using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;

namespace Pallasite.Game;

/// <summary>
/// What a guild does to other processes. A guild that is removed (disbanded by its leader or deleted by staff), a
/// member whose leader state changes and the permissions of a rank are announced through the shared cache, and each
/// process refreshes its own members from the database, so nobody keeps a guild or rights that are gone until the next
/// login. A lost message is covered by <c>IsStillMemberAsync</c>, which the guild actions ask. At start it also deletes the guilds a crash left with no member.
/// </summary>
public sealed class GuildSync(ICacheManager cache, IServiceScopeFactory scopes, ILogger<GuildSync> logger,
    IServiceProvider? services = null, IWorld? world = null) : ILoadable
{
    private const string Channel = "guild:removed";
    private readonly Guid _id = Guid.NewGuid();

    public sealed class Message
    {
        public Guid OwnerCore { get; set; }
        public uint GuildId { get; set; }

        /// <summary>The member to refresh; 0 for every member of the guild</summary>
        public uint PlayerId { get; set; }
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        var subscriber = cache.Shared.Subscribe();
        subscriber.Register<Message>(Channel, OnMessage);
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

    /// <summary>Tells the other processes; the caller refreshes its own members</summary>
    public async Task AnnounceRemovedAsync(uint guildId) => await AnnounceChangedAsync(guildId, 0);

    /// <summary>Something changed for a member (<paramref name="playerId"/>) or for all of the guild (0)</summary>
    public async Task AnnounceChangedAsync(uint guildId, uint playerId) =>
        await cache.Shared.PublishAsync(Channel, new Message { OwnerCore = _id, GuildId = guildId, PlayerId = playerId });

    private void OnMessage(Message message)
    {
        if (message.OwnerCore == _id || world is null) return;
        void Refresh()
        {
            var members = message.PlayerId == 0
                ? world.GetGuildMembers(message.GuildId).ToList()
                : world.GetPlayerById(message.PlayerId) is { } one ? [one] : new List<IPlayerEntity>();
            foreach (var member in members)
            {
                _ = RefreshAsync(member);
            }
        }

        if (services?.GetService<SimulationThread>() is { } sim && !sim.IsCurrent) sim.Posted.Enqueue(Refresh);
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
