using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Guild;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities.Guilds;
using static Pallasite.Game.GuildWars.GuildWarManager;

namespace Pallasite.Game.GuildWars;

/// <summary>The score of a war and the ladder: what a kill gives, the scores written, and the end with its result (the numbers: <see cref="LadderRules"/>)</summary>
internal sealed class GuildWarScore(GuildWarBook book, IWorld world)
{
    /// <summary>A kill between two guilds at war (the caller asked): the victim's level, less for the same victim again</summary>
    public bool Killed(IPlayerEntity killer, IPlayerEntity victim)
    {
        var mine = killer.Player.GuildId!.Value;
        var points = victim.Player.Level;
        var war = book.Wars.Find(w => w.Status == GuildWarStatus.OnWar && !w.Over && w.Has(mine) && w.Has(victim.Player.GuildId!.Value));
        if (war is null) return false;
        if (war.Type != 0)
        {
            // one point a kill, on the war's own map only; elsewhere the two are enemies too, and it counts for nothing. A flag war counts flags
            if (war.Type != War.FlagType && ReferenceEquals(killer.Map, war.Copy)) Score(war, mine, 1, 0);
            return true;
        }

        // a kill of a player the guild killed a moment ago scores less, then nothing (LadderRules.KillPoints)
        var key = (mine, victim.Player.Id);
        var known = war.Recent.TryGetValue(key, out var last);
        var recent = known && book.Now - last.At <= TimeSpan.FromMinutes(book.Options.RepeatKillMinutes) ? last.Times : 0;
        war.Recent[key] = (book.Now, recent + 1);
        var scored = LadderRules.KillPoints(points, recent);
        var fresh = known ? 0 : 1;
        Score(war, mine, scored, fresh);
        return true;
    }

    /// <summary>A point, here and told to the other processes</summary>
    public void Score(War war, uint guild, int points, int newKill)
    {
        if (ApplyPoint(war, guild, points, newKill)) book.Announce(book.Of(MessageKind.Point, war, m => (m.Guild, m.Points, m.NewKill) = (guild, points, newKill)));
    }

    /// <summary>False: not counted</summary>
    public bool ApplyPoint(War war, uint guild, int points, int newKill)
    {
        if (!war.Has(guild) || war.Over) return false; // no point after the time is up
        if (guild == war.A) (war.ScoreA, war.KillsA) = (war.ScoreA + points, war.KillsA + newKill);
        else (war.ScoreB, war.KillsB) = (war.ScoreB + points, war.KillsB + newKill);
        war.Dirty = true;
        if (book.LimitReached(war))
        {
            war.Over = true; // nothing more scores; the clock writes the end
            book.PublishRunning();
        }

        var packet = new GuildWarPoint { Gaining = guild, Other = war.Other(guild), Points = war.ScoreOf(guild) };
        foreach (var member in book.MembersOf(war.A, war.B)) member.Connection.Send(packet);
        foreach (var watcher in Watchers(war)) watcher.Connection.Send(packet);
        return true;
    }

    // those who watch this war and are of neither guild: a member of one is told as a member
    private static IEnumerable<World.Entities.PlayerEntity> Watchers(War war) =>
        war.Copy?.Entities.OfType<World.Entities.PlayerEntity>().Where(x => x.WarWatching && !(x.Player.GuildId is { } guild && war.Has(guild))) ?? [];

    public async Task FlushAsync(War war)
    {
        try
        {
            await book.Store.SaveScoresAsync(war.Id, war.ScoreA, war.ScoreB, war.KillsA, war.KillsB, book.Stop);
        }
        catch
        {
            war.Dirty = true; // written again with the next flush
            throw;
        }
    }

    /// <summary>
    /// Writes the end of the war and tells it. With <paramref name="lostBefore"/>, a draw, and only when the process that serves the war's map
    /// has not been heard of since then: the row decides
    /// </summary>
    public async Task EndAsync(War war, DateTime? lostBefore = null)
    {
        // the ladder of a war on a map does not ask for kills of different victims
        var end = await book.Store.EndAsync(war.Id, war.ScoreA, war.ScoreB, war.KillsA, war.KillsB,
            war.Type == 0 ? book.Options.LadderMinKills : 0, book.Now, TimeSpan.FromHours(book.Options.LadderRepeatHours),
            lostBefore is null ? war.Outcome : 0, lostBefore, book.Stop);
        if (end is null)
        {
            await FollowRowAsync(war); // the map's process is there, or another core ended it: its message may never come
            return;
        }

        var message = book.Of(MessageKind.Ended, war, m => (m.Winner, m.WinnerPoints, m.LoserPoints) = (end.Winner ?? 0, end.WinnerPoints, end.LoserPoints));
        ApplyEnded(war, message);
        await book.AnnounceAsync(message);
    }

    /// <summary>Does here what the row says another core did to the war, and tells it: a message that did not come changes nothing</summary>
    public async Task FollowRowAsync(War war)
    {
        var row = await book.Store.StateAsync(war.Id, book.Stop);
        switch (row?.Status)
        {
            case GuildWarStatus.OnWar:
                book.ApplyStarted(war);
                break;
            case GuildWarStatus.Ended:
                var (_, scoreA, scoreB, winner, winnerPoints, loserPoints) = row.Value;
                ApplyEnded(war, book.Of(MessageKind.Ended, war,
                    m => (m.ScoreA, m.ScoreB, m.Winner, m.WinnerPoints, m.LoserPoints) = (scoreA, scoreB, winner, winnerPoints, loserPoints)));
                break;
            case GuildWarStatus.Dropped:
                book.ApplyDropped(war, Texts.War.Cancelled, true);
                break;
            case null:
                book.Remove(war);
                break;
        }
    }

    public void ApplyEnded(War war, Message end)
    {
        if (!book.Remove(war, fought: true)) return;
        (war.ScoreA, war.ScoreB) = (end.ScoreA, end.ScoreB);
        book.PublishRunning();
        foreach (var member in book.MembersOf(war.A, war.B))
        {
            var mine = member.Player.GuildId!.Value;
            var enemy = war.NameOf(war.Other(mine));
            var (own, theirs) = (war.ScoreOf(mine), war.ScoreOf(war.Other(mine)));
            if (end.Winner == 0) member.SendText(Texts.War.Draw, enemy, own, theirs);
            else
            {
                member.SendText(end.Winner == mine ? Texts.War.Won : Texts.War.Lost, enemy, own, theirs);
                member.SendText(Texts.War.Ladder, end.Winner == mine ? end.WinnerPoints : end.LoserPoints);
            }

            GuildWarBook.Tell(member, war, GuildWarPhase.End);
        }

        foreach (var watcher in Watchers(war)) watcher.Connection.Send(new GuildWarState { Guild = war.A, Enemy = war.B, Type = war.Type, Phase = GuildWarPhase.End });

        GuildWarBook.SendList(world.GetPlayers(), [(war.A, war.B)], end: true);
    }
}
