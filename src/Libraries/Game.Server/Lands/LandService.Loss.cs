using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.Lands;

// The loss of a plot by a guild whose members stay away (docs/design/guild-land.md). A disbanded guild's plot goes with its row (cascade)
// and is taken from the world by RefreshAsync, like any change of the owners
internal sealed partial class LandService
{
    /// <summary>How often the count is looked at. A day counts once, however often</summary>
    internal static readonly TimeSpan PassPace = TimeSpan.FromMinutes(10);

    private DateTime UtcNow => (time ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>A member entered the game: written off the tick, on its own</summary>
    private void LoggedIn(IPlayerEntity player)
    {
        if (AgentNpc == 0 || player.Player.GuildId is not { } guild) return;
        var now = UtcNow;
        GameEventManager.RunWithoutWaiting(Task.Run(async () =>
        {
            using var scope = scopes.CreateScope();
            await GuildLand.LoginAsync(scope.ServiceProvider.GetRequiredService<GameDbContext>(), guild, now, CancellationToken.None);
        }), logger);
    }

    /// <summary>
    /// Counts the day for the plots of the maps this process runs, and takes from the world those that are lost. Called on the tick (and at
    /// the start, before it)
    /// </summary>
    internal async Task PassAsync()
    {
        var days = services.GetRequiredService<IOptions<GameOptions>>().Value.GuildLand.IdleDays;
        var mine = _plots.Values.Where(x => RealMap(x.Map!) is not null).Select(x => x.Id).ToList();
        if (days == 0 || mine.Count == 0) return;

        var now = UtcNow;
        var idle = await Task.Run(() => LoseIdleAsync(mine, days, now));
        if (idle.Count == 0) return;

        // whatever the deletes answered: one whose answer was lost says "nothing" at its retry, and the plot is gone all the same
        await RefreshAsync(); // the agents back, the buildings gone
        foreach (var (_, guild) in idle)
        {
            foreach (var member in _world!.GetGuildMembers(guild)) GameEventManager.RunWithoutWaiting(member.RefreshGuildAsync(), logger);
            if (sync is not null) await sync.AnnounceChangedAsync(guild, 0);
        }
    }

    /// <summary>Off the tick. The plots that had the days, lost now or not</summary>
    private async Task<List<(uint Plot, uint Guild)>> LoseIdleAsync(List<uint> mine, int days, DateTime now)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var idle = new List<(uint Plot, uint Guild)>();
        try
        {
            idle = await GuildLand.CountAsync(db, mine, days, now, CancellationToken.None);
            foreach (var (plot, guild) in idle)
            {
                if (await GuildLand.LoseAsync(db, plot, guild, days, CancellationToken.None))
                    logger.LogInformation("Guild land: the guild {GuildId} lost its plot, no member entered the game for {Days} days", guild, days);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Guild land: the days without a login or a loss could not be written: the next pass does it");
        }

        return idle;
    }
}
