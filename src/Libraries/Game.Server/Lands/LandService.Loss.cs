using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.Lands;

// The loss of a plot by a guild whose members stay away (docs/design/guilds/guild-land.md). A disbanded guild's plot goes with its row (cascade)
// and is taken from the world by RefreshAsync, like any change of the owners
internal sealed partial class LandService
{
    /// <summary>How often the count is looked at. A day counts once, however often</summary>
    internal static readonly TimeSpan PassPace = TimeSpan.FromMinutes(10);

    private int IdleDays => services.GetRequiredService<IOptions<GameOptions>>().Value.GuildLand.IdleDays;

    /// <summary>There are plots and a number of days after which they are lost</summary>
    internal bool LosesPlots => _plots.Count > 0 && IdleDays > 0;

    private DateTime UtcNow => (time ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>The login of each guild that this process wrote last: its day and the write</summary>
    private readonly Dictionary<uint, (int Day, Task Write)> _logins = [];

    /// <summary>Login writes started by this process</summary>
    internal int LoginWrites { get; private set; }

    /// <summary>A member of a guild with a plot entered the game: written off the tick, on its own</summary>
    private void LoggedIn(IPlayerEntity player)
    {
        if (player.Player.GuildId is not { } guild || !_owners.Values.Any(x => x.Guild == guild)) return;
        GameEventManager.RunWithoutWaiting(WriteLoginAsync(guild), logger);
    }

    /// <summary>Once a day for each guild (and again after a write that failed). On the tick</summary>
    private Task WriteLoginAsync(uint guild)
    {
        var now = UtcNow;
        var today = GuildLand.DayOf(now);
        if (_logins.TryGetValue(guild, out var last) && last.Day == today && !last.Write.IsFaulted)
#pragma warning disable VSTHRD003 // started here, on the tick: nothing waits for it on the tick
            return last.Write;
#pragma warning restore VSTHRD003
        var write = Task.Run(async () =>
        {
            using var scope = scopes.CreateScope();
            await GuildLand.LoginAsync(scope.ServiceProvider.GetRequiredService<GameDbContext>(), guild, now, CancellationToken.None);
        });
        _logins[guild] = (today, write);
        LoginWrites++;
        return write;
    }

    /// <summary>
    /// Counts the day for the plots of the maps this process runs, and takes from the world those that are lost. A guild with a member in the
    /// game here counts as logged in today, first. Called on the tick (and at the start, before it)
    /// </summary>
    internal async Task PassAsync()
    {
        var days = IdleDays;
        if (days == 0 || _world is null) return;
        // any plot's guild, also one of a map that another process runs: only this process sees these members
        var here = _owners.Where(x => _world.GetGuildMembers(x.Value.Guild).Any())
            .Select(x => (Plot: x.Key, Write: WriteLoginAsync(x.Value.Guild))).ToList();
        var mine = _plots.Values.Where(x => RealMap(x.Map!) is not null).Select(x => x.Id).ToList();

        var now = UtcNow;
        var idle = await Task.Run(() => LoseIdleAsync(here, mine, days, now));
        if (idle.Count == 0) return;

        // whatever the deletes answered: one whose answer was lost says "nothing" at its retry, and the plot is gone all the same
        await RefreshAsync(); // the agents back, the buildings gone
        foreach (var (_, guild) in idle)
        {
            foreach (var member in _world.GetGuildMembers(guild)) GameEventManager.RunWithoutWaiting(member.RefreshGuildAsync(), logger);
            if (sync is not null) await sync.AnnounceChangedAsync(guild, 0);
        }
    }

    /// <summary>Off the tick. The plots that had the days, lost now or not</summary>
    private async Task<List<(uint Plot, uint Guild)>> LoseIdleAsync(List<(uint Plot, Task Write)> logins, List<uint> mine, int days, DateTime now)
    {
        var idle = new List<(uint Plot, uint Guild)>();
        try
        {
            Exception? failed = null;
            foreach (var (plot, write) in logins) // a member in the game is written before anything is counted
            {
                try
                {
#pragma warning disable VSTHRD003 // started on the tick by this service; this runs off it
                    await write;
#pragma warning restore VSTHRD003
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    mine.Remove(plot); // not counted nor lost in this pass, the others are
                    failed = e;
                }
            }

            if (failed is not null) logger.LogWarning(failed, "Guild land: a login could not be written: its plot is left for the next pass");
            if (mine.Count == 0) return idle;
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var far = await GuildLand.ResyncAsync(db, mine, now, CancellationToken.None);
            if (far > 0) logger.LogWarning("Guild land: {Count} plots had a day counted far from today (a long stop, or a wrong clock): set to today, not counted", far);
            idle = await GuildLand.CountAsync(db, mine, days, now, CancellationToken.None);
            foreach (var (plot, guild) in idle)
            {
                if (await GuildLand.LoseAsync(db, plot, guild, days, CancellationToken.None) is { } buildings)
                    logger.LogInformation("Guild land: the guild {GuildId} lost the plot {PlotId} and {Buildings} buildings, no member entered the game for {Days} days",
                        guild, plot, buildings, days);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Guild land: the days without a login or a loss could not be written: the next pass does it");
        }

        return idle;
    }
}
