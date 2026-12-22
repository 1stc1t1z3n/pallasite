using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;

namespace Pallasite.Game;

/// <summary>
/// What a guild does to other processes. A guild that is removed (disbanded by its leader or deleted by staff) is
/// announced through the shared cache, and each process refreshes its own members, so nobody keeps the id of a guild
/// that is gone until the next login. At start it also deletes the guilds a crash left with no member.
/// </summary>
internal sealed class GuildSync(ICacheManager cache, IServiceScopeFactory scopes, ILogger<GuildSync> logger,
    IWorld? world = null, SimulationThread? simulation = null) : ILoadable
{
    private const string Channel = "guild:removed";
    private readonly Guid _id = Guid.NewGuid();

    public sealed class Message
    {
        public Guid OwnerCore { get; set; }
        public uint GuildId { get; set; }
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
    public async Task AnnounceRemovedAsync(uint guildId) =>
        await cache.Shared.PublishAsync(Channel, new Message { OwnerCore = _id, GuildId = guildId });

    private void OnMessage(Message message)
    {
        if (message.OwnerCore == _id || world is null) return;
        void Refresh()
        {
            foreach (var member in world.GetGuildMembers(message.GuildId).ToList())
            {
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
