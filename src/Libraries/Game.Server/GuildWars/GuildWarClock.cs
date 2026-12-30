using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using static Pallasite.Game.GuildWars.GuildWarManager;

namespace Pallasite.Game.GuildWars;

/// <summary>The clock of the wars: what runs out, starts and ends by itself, and when the scores are written</summary>
internal sealed class GuildWarClock(ILogger<GuildWarManager> logger, GuildWarBook book, GuildWarDeclarations declarations, GuildWarScore score)
{
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HostGrace = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HostLost = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SidesWatchedFrom = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan NobodyWaits = TimeSpan.FromMinutes(1);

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
            if (war.Status != GuildWarStatus.OnWar || war.Over || (now < war.EndsAt && !book.LimitReached(war))) continue;
            war.Over = true;
            over = true;
        }

        if (over) book.PublishRunning();
        foreach (var war in book.Wars.ToArray())
        {
            if (war.Busy) continue;
            if (war.Type != 0 && war.Open && MapStep(war, now)) continue;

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

    /// <summary>What a war on a map of its own asks of this process; true when there is nothing else to do with it now</summary>
    private bool MapStep(War war, DateTime now)
    {
        if (book.HostsWarMap(war.Type))
        {
            // opened, started and, after a stop, cancelled by the process that serves the map
            if (war.Status == GuildWarStatus.Waiting || war.Orphan)
            {
                AdvanceMap(war, now);
                return true;
            }

            if (war.Over) return false;
            WatchSides(war, now);
            return !war.Over && Look(war, now, () => BeatAsync(war));
        }

        if (war.Status == GuildWarStatus.Waiting)
        {
            if (!war.ToldWhere && book.OtherWarChannel is { } there && now >= war.StartsAt.AddSeconds(-book.Options.WarStartSeconds))
            {
                war.ToldWhere = true;
                foreach (var member in book.MembersOf(war.A, war.B)) member.SendText(Texts.War.GroundsElsewhere, there);
            }

            // the process that serves the map would have started it by now: it is down, and the others let the wait run out
            if (now >= war.StartsAt + HostGrace) Run(war, () => GiveUpAsync(war));
            return true;
        }

        // a running war whose map's process has not been heard of for long ends as a draw
        return !war.Over && Look(war, now, () => score.EndAsync(war, book.Now - HostLost));
    }

    private bool Look(War war, DateTime now, Func<Task> work)
    {
        if (now - war.LastLook < LookEvery) return false;
        war.LastLook = now;
        Run(war, work);
        return true;
    }

    private async Task BeatAsync(War war)
    {
        if (await book.Store.TouchHostAsync(war.Id, book.Now, book.Stop)) return;
        // it runs no more: others ended it while this process could not be heard
        if ((await book.Store.StateAsync(war.Id, book.Stop))?.Status != GuildWarStatus.OnWar) score.ApplyEnded(war, book.Of(MessageKind.Ended, war));
    }

    // looked at each second, so a side that goes empty is told at once
    private void WatchSides(War war, DateTime now)
    {
        if (war.Copy is not { } copy || now < war.StartsAt + SidesWatchedFrom) return;
        var (a, b) = (0, 0);
        foreach (var entity in copy.Entities)
        {
            // a fighter counts while he lies dead too, until he is taken out; an unseen member of the staff does not count
            if (entity is not PlayerEntity { Invisible: false, Player.GuildId: { } guild }) continue;
            if (guild == war.A) a++;
            else if (guild == war.B) b++;
        }

        var overA = WaitedForNobody(war.A, a, ref war.NobodyA, now);
        var overB = WaitedForNobody(war.B, b, ref war.NobodyB, now);
        if (!overA && !overB) return;

        war.Outcome = LadderRules.EmptySideOutcome(now - war.StartsAt, a, b, war.ScoreA, war.ScoreB);
        war.Over = true;
        book.PublishRunning();
    }

    private bool WaitedForNobody(uint guild, int there, ref DateTime? until, DateTime now)
    {
        if (there > 0) until = null;
        else if (until is null)
        {
            until = now + NobodyWaits;
            foreach (var member in book.MembersOf(guild)) member.SendText(Texts.War.NobodyThere);
        }

        return now >= until;
    }

    /// <summary>False when the war is over or something is being done to it now</summary>
    public bool Cancel(War war)
    {
        if (war.Over || war.Busy) return false;
        Run(war, () => CancelAsync(war));
        return true;
    }

    private void AdvanceMap(War war, DateTime now)
    {
        if (war.Orphan) Run(war, () => CancelAsync(war));
        else if (war.Copy is null)
        {
            if (now < war.StartsAt.AddSeconds(-book.Options.WarStartSeconds) || book.OpenCopy(war)) return;
            logger.LogWarning("Guild war {WarId} cancelled: no war ground (no map, or the {Max} of Game:Guild:WarMapMaxCopies are taken)", war.Id, book.Options.WarMapMaxCopies);
            Run(war, () => CancelAsync(war, Texts.War.NoGround));
        }
        else if (now >= war.StartsAt) Run(war, () => StartAsync(war));
    }

    // ponytail: the other processes of the realm still tell their members only that it was cancelled
    private async Task CancelAsync(War war, Text? why = null)
    {
        await book.Store.DropAsync(war.Id, book.Now, book.Stop);
        book.ApplyDropped(war, why ?? Texts.War.Cancelled, true);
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
