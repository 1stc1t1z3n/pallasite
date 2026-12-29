using Pallasite.Game.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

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

    /// <summary>
    /// A guild skill was cast: the members on the other processes who can have it get it, and all of the guild is refreshed (the spirit changed).
    /// An implementation that does not know it only refreshes them.
    /// </summary>
    Task AnnounceCastAsync(uint guildId, GuildSkillCast cast) => AnnounceChangedAsync(guildId, 0);

    /// <summary>
    /// A member has a new level: the members on the other processes get his line of the guild window.
    /// An implementation that does not know it tells nothing.
    /// </summary>
    Task AnnounceLevelAsync(uint guildId, uint playerId, byte level) => Task.CompletedTask;
}

/// <summary>
/// What a guild does to other processes. A guild that is removed (disbanded by its leader or deleted by staff), a
/// member whose leader state changes and the permissions of a rank are announced through the shared cache, and each
/// process refreshes its own members from the database, so nobody keeps a guild or rights that are gone until the next
/// login. A guild skill cast on one process is carried the same way. A lost message is covered by <c>IsStillMemberAsync</c>, which the guild actions ask. At start it also deletes the guilds a crash left with no member.
/// </summary>
internal sealed class GuildSync(ICacheManager cache, IServiceScopeFactory scopes, ILogger<GuildSync> logger,
    SimulationThread? simulation = null, IWorld? world = null, IOptions<GameOptions>? options = null,
    TimeProvider? time = null) : IGuildSync, ILoadable
{
    private const string Channel = GuildChangedMessage.Channel;
    private readonly Guid _id = Guid.NewGuid();
    // the last cast of another process given here: when it was received, by the clock of this process, and when it says it was made (tick only)
    private readonly Dictionary<(uint Guild, int Index), (long Received, DateTimeOffset At)> _casts = [];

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

    /// <inheritdoc />
    public async Task AnnounceCastAsync(uint guildId, GuildSkillCast cast)
    {
        GuildChanged?.Invoke(guildId);
        await cache.Shared.PublishAsync(Channel, new GuildChangedMessage { OwnerCore = _id, GuildId = guildId, Cast = cast });
    }

    /// <inheritdoc />
    public async Task AnnounceLevelAsync(uint guildId, uint playerId, byte level)
    {
        try
        {
            await cache.Shared.PublishAsync(Channel, new GuildChangedMessage { OwnerCore = _id, GuildId = guildId, PlayerId = playerId, Level = level });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The other processes could not be told of a member's level (guild {GuildId})", guildId);
        }
    }

    private void OnMessage(GuildChangedMessage message)
    {
        if (message.OwnerCore == _id || world is null) return;
        var withdrawDays = options?.Value.Guild.WithdrawDelayDays ?? 1;
        void Refresh()
        {
            if (message.Level is { } level)
            {
                foreach (var member in world.GetGuildMembers(message.GuildId)) (member as PlayerEntity)?.TellGuildLevel(message.PlayerId, level);
                return;
            }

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

            if (message.Cast is { } cast) _ = ReceiveCastAsync(message.GuildId, cast);
        }

        if (simulation is { } sim && !sim.IsCurrent) sim.Posted.Enqueue(Refresh);
        else Refresh();
    }

    /// <summary>
    /// A cast made on another process: the row of the guild says whether the caster may cast and what the skill gives, the options how long, and this
    /// process who is at war and can have it. One cast in half the guild's wait counts, by the clock of this process: the same message twice or an
    /// older one gives nothing more
    /// </summary>
    internal async Task ReceiveCastAsync(uint guildId, GuildSkillCast cast)
    {
        try
        {
            if (cast.Index is < 0 or >= GuildSkills.Count || options?.Value.Guild is not { } rules || world is null || !world.GetGuildMembers(guildId).Any()) return;
            var clock = time ?? TimeProvider.System;
            var halfWait = TimeSpan.FromSeconds(GuildSkills.Option(rules.SkillWaitSeconds, cast.Index, 480) / 2.0);
            bool GivenAlready() => _casts.TryGetValue((guildId, cast.Index), out var last)
                                   && (cast.At == last.At || clock.GetElapsedTime(last.Received) < halfWait);
            if (GivenAlready()) return; // saves the read; the check that counts is the one after it
            GuildData? guild;
            await using (var scope = scopes.CreateAsyncScope())
            {
                guild = await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildByIdAsync(guildId);
            }

            // no await from here on: two of the same message cannot both pass
            if (guild is null || GivenAlready()) return;
            var now = clock.GetUtcNow();
            var age = cast.At < now ? now - cast.At : TimeSpan.Zero; // the clock of the other process may be a little ahead
            if (GuildSkillActions.Receive(world, guild, cast, rules, age)) _casts[(guildId, cast.Index)] = (clock.GetTimestamp(), cast.At);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "A guild skill cast on another process was not given here (guild {GuildId})", guildId);
        }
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
