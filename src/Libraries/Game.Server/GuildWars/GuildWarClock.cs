using Microsoft.Extensions.Logging;
using Pallasite.Game.Persistence.Entities.Guilds;
using static Pallasite.Game.GuildWars.GuildWarManager;

namespace Pallasite.Game.GuildWars;

/// <summary>The clock of the wars: what runs out, starts and ends by itself, and when the scores are written</summary>
internal sealed class GuildWarClock(ILogger<GuildWarManager> logger, GuildWarBook book, GuildWarDeclarations declarations, GuildWarScore score)
{
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HostGrace = TimeSpan.FromSeconds(10);

    /// <summary>Once a second on the tick: declarations that ran out, wars that start or end, scores to write</summary>
    public void Advance()
    {
        var now = book.Now;
        declarations.ForgetPaces(now);
        book.CloseLeft();

        // the time is up: the war leaves the running pairs at once, before anything is written (a slow or refused write,
        // or a core that lost the race to end it, changes nothing about the hits)
        var over = false;
        foreach (var war in book.Wars)
        {
            if (war.Status != GuildWarStatus.OnWar || war.Over || now < war.EndsAt) continue;
            war.Over = true;
            over = true;
        }

        if (over) book.PublishRunning();
        foreach (var war in book.Wars.ToArray())
        {
            if (war.Busy) continue;
            // a war on a map of its own is opened, started and, after a stop, cancelled by the process that serves the map
            if (war.Type != 0 && war.Open)
            {
                if (war.Status == GuildWarStatus.Waiting || war.Orphan)
                {
                    if (book.HostsWarMap) AdvanceMap(war, now);
                    // the process that serves the map would have started it by now: it is down, and the others let the wait run out
                    else if (war.Status == GuildWarStatus.Waiting && now >= war.StartsAt + HostGrace) Run(war, () => GiveUpAsync(war));
                    continue;
                }
            }

            switch (war.Status)
            {
                case GuildWarStatus.Declared when now >= war.ExpiresAt:
                    Run(war, () => ExpireAsync(war));
                    break;
                case GuildWarStatus.Waiting when now >= war.StartsAt:
                    Run(war, () => StartAsync(war));
                    break;
                case GuildWarStatus.OnWar when war.Over:
                    Run(war, () => score.EndAsync(war));
                    break;
                case GuildWarStatus.OnWar when war.Dirty && now - war.LastFlush >= FlushEvery:
                    war.Dirty = false;
                    war.LastFlush = now;
                    Run(war, () => score.FlushAsync(war));
                    break;
            }
        }
    }

    private void AdvanceMap(War war, DateTime now)
    {
        if (war.Orphan) Run(war, () => CancelAsync(war));
        else if (war.Copy is null)
        {
            if (now >= war.StartsAt.AddSeconds(-book.Options.WarStartSeconds) && !book.OpenCopy(war)) Run(war, () => CancelAsync(war));
        }
        else if (now >= war.StartsAt) Run(war, () => StartAsync(war));
    }

    private async Task CancelAsync(War war)
    {
        await book.Store.DropAsync(war.Id, book.Now, book.Stop);
        book.ApplyDropped(war, Texts.War.Cancelled, true);
        await book.AnnounceAsync(book.Of(MessageKind.Cancelled, war));
    }

    private void Run(War war, Func<Task> work)
    {
        war.Busy = true;
        _ = FinishAsync();

        async Task FinishAsync()
        {
            try
            {
                await work();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Guild war {WarId} could not be advanced", war.Id);
            }
            finally
            {
                war.Busy = false;
            }
        }
    }

    // each core does what its clock says; the database lets one do the change and the others apply the same result
    private async Task ExpireAsync(War war)
    {
        await book.Store.DropAsync(war.Id, book.Now, book.Stop);
        book.ApplyDropped(war, Texts.War.Expired, false);
    }

    private async Task StartAsync(War war)
    {
        var (a, b) = (await book.GuildAsync(war.A), await book.GuildAsync(war.B));
        if (a is null || b is null || a.Members.Length < book.Options.WarMinMembers || b.Members.Length < book.Options.WarMinMembers ||
            war.Type != 0 && (a.LadderPoints <= 0 || b.LadderPoints <= 0 || !await book.IsOwnerOnlineAsync(a) || !await book.IsOwnerOnlineAsync(b)))
        {
            await book.Store.DropAsync(war.Id, book.Now, book.Stop);
            book.ApplyDropped(war, Texts.War.Cancelled, true);
            return;
        }

        if (await book.Store.StartAsync(war.Id, book.Stop))
        {
            book.ApplyStarted(war);
            await book.AnnounceAsync(book.Of(MessageKind.Started, war));
            return;
        }

        // another core started it, or it is gone (staff delete): read the state
        await FollowRowAsync(war);
    }

    private async Task GiveUpAsync(War war)
    {
        // only a row that still waits: one that started at the last moment is followed, not dropped
        if (!await book.Store.DropWaitingAsync(war.Id, book.Now, book.Stop))
        {
            await FollowRowAsync(war);
            return;
        }

        book.ApplyDropped(war, Texts.War.Cancelled, true);
        await book.AnnounceAsync(book.Of(MessageKind.Cancelled, war));
    }

    private async Task FollowRowAsync(War war)
    {
        switch ((await book.Store.StateAsync(war.Id, book.Stop))?.Status)
        {
            case GuildWarStatus.OnWar:
                book.ApplyStarted(war);
                break;
            case null or GuildWarStatus.Dropped:
                book.Remove(war);
                break;
        }
    }
}
