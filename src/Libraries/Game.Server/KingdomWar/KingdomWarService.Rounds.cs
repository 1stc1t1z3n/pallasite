using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.KingdomWar;

// The rounds on the Holy Land and their points (docs/design/combat/kingdom-war.md). All on the tick
internal sealed partial class KingdomWarService
{
    /// <summary>The score of one kingdom in the round that runs</summary>
    internal struct KingdomScore
    {
        public int Points;

        /// <summary>When it reached them, on the server's monotonic clock: between equal points the earlier is ahead</summary>
        public long ReachedAt;
    }

    private static readonly TimeSpan ScoreEvery = TimeSpan.FromSeconds(5);

    /// <summary>A kill on the Holy Land, counted to the killer's kingdom. A fall by anything but a fighter of another kingdom, or of one whose kingdom is out, counts for nobody</summary>
    private void Count(Run run, Fighter victim, PlayerEntity fallen)
    {
        if (run.Round is not (RoundOne or RoundTwo) || run.Grounds[victim.Kingdom].Out || Scorer(run, fallen.Slayer) is not { } scorer || scorer.Kingdom == victim.Kingdom) return;

        var pair = (scorer.Character, victim.Character);
        if (run.Counted.TryGetValue(pair, out var last) && Time.GetElapsedTime(last) < TimeSpan.FromSeconds(Options.SameVictimSeconds)) return;
        var now = Time.GetTimestamp();
        run.Counted[pair] = now;
        var points = KingdomWarScore.Of(Options.Points, victim.Level);
        if (logger.IsEnabled(LogLevel.Information))
        {
            // the points are the one result that cannot be taken back: staff can see where each came from
            logger.LogInformation("Kingdom war {War}: round {Round}, {Killer} (account {KillerAccount}, {KillerKingdom}) killed {Victim} (account {VictimAccount}, {VictimKingdom}, level {Level}): {Points} points",
                run.Id, run.Round, scorer.Character, fallen.Slayer!.Player.AccountId, scorer.Kingdom, victim.Character, fallen.Player.AccountId, victim.Kingdom, victim.Level, points);
        }

        Score(run, scorer.Kingdom, points);
    }

    private void Score(Run run, EEmpire kingdom, int points)
    {
        if (points == 0) return;
        var score = run.Scores.GetValueOrDefault(kingdom);
        (score.Points, score.ReachedAt) = (score.Points + points, Time.GetTimestamp());
        run.Scores[kingdom] = score;
        run.ScoreChanged = true;
        if (score.Points < Options.RoundPoints) return;
        if (run.Round == RoundOne) EndRoundOne(run);
        else run.Reached ??= kingdom; // the next update ends the round: not inside the blow
    }

    /// <summary>
    /// Once a tick after the gates: the fighting begins when every gate has opened or its kingdom is out; a kingdom with nobody left is out;
    /// round one ends at its time; the score is told at most every 5 s. False when the war has ended
    /// </summary>
    private bool RunRounds(World.World world, Run run, bool allOpen)
    {
        if (run.Round == 0 && !allOpen) return true;
        var left = 0;
        foreach (var ground in run.Grounds.Values)
        {
            if (ground.Out) continue;
            if (Standing(world, run, ground.Kingdom) > 0)
            {
                left++;
                continue;
            }

            ground.Out = true;
            Tell(Texts.KingdomWar.Emptied, Name(ground.Kingdom));
            logger.LogInformation("Kingdom war {War}: {Kingdom} is out, nobody of it is left", run.Id, ground.Kingdom);
        }

        if (run.Round == Waiting)
        {
            if (left < 2)
            {
                Tell(Texts.KingdomWar.CalledOff);
                Stop();
                return false;
            }

            StartRound(run, left == 2 ? RoundTwo : RoundOne);
            return true;
        }

        if (left == 0)
        {
            Stop();
            return false;
        }

        var elapsed = Time.GetElapsedTime(run.RoundStartedAt);
        switch (run.Round)
        {
            case RoundOne:
                if (left < 3) StartRound(run, RoundTwo); // one emptied: the two that stay go on
                else if (elapsed >= TimeSpan.FromMinutes(Options.RoundOneMinutes)) EndRoundOne(run);
                break;
            case RoundTwo:
                var time = elapsed >= TimeSpan.FromMinutes(Options.RoundTwoMinutes);
                if (left > 1 && run.Reached is null && !time)
                {
                    RespawnLandMonsters(run);
                    break;
                }

                // the only one left has won, whatever the score says
                if ((left == 1 ? Left(run) : run.Reached ?? Ahead(world, run)) is { } winner) return StartBoss(run, winner);
                Tell(Texts.KingdomWar.NoWinner);
                Stop();
                return false;
            case BossRound:
                if (elapsed < TimeSpan.FromMinutes(Options.BossMinutes)) break;
                Tell(Texts.KingdomWar.BossStands);
                Stop();
                return false;
            case BossDown:
                if (elapsed < TimeSpan.FromSeconds(Options.AfterBossSeconds)) break;
                Stop();
                return false;
        }

        if (run.ScoreChanged && (run.ScoreToldAt is not { } told || Time.GetElapsedTime(told) >= ScoreEvery)) TellScore(world, run);
        return true;
    }

    /// <summary>The kingdom that is behind goes out, and is moved away; round two starts from 0</summary>
    internal void EndRoundOne(Run run)
    {
        if (services.GetRequiredService<IWorld>() is not World.World world) return;
        (EEmpire Kingdom, int Points, long ReachedAt, int Standing)? behind = null;
        foreach (var ground in run.Grounds.Values)
        {
            if (ground.Out) continue;
            var score = run.Scores.GetValueOrDefault(ground.Kingdom);
            var of = (ground.Kingdom, score.Points, score.ReachedAt, Present(world, run, ground.Kingdom));
            if (behind is not { } worst || KingdomWarScore.Behind(of, worst)) behind = of;
        }

        if (behind is not { } loser) return;
        TellScore(world, run);
        LogTotals(run);
        run.Round = Waiting; // told: StartRound has nothing left to log
        run.Grounds[loser.Kingdom].Out = true;
        Tell(Texts.KingdomWar.RoundLost, Name(loser.Kingdom));
        logger.LogInformation("Kingdom war {War}: {Kingdom} goes out of round one with {Points} points", run.Id, loser.Kingdom, loser.Points);
        StartRound(run, RoundTwo);
    }

    private void LogTotals(Run run)
    {
        if (run.Round is RoundOne or RoundTwo && logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("Kingdom war {War}: round {Round} ends: {Score}", run.Id, run.Round, ScoreLine(run, Language.En));
    }

    private void StartRound(Run run, int round)
    {
        LogTotals(run); // a round one that ended because a kingdom emptied
        run.Round = round;
        run.RoundStartedAt = Time.GetTimestamp();
        run.Scores.Clear();
        run.ScoreChanged = false;
        if (round == RoundOne) Tell(Texts.KingdomWar.RoundOne, Options.RoundPoints, Options.RoundOneMinutes);
        else
        {
            Tell(Texts.KingdomWar.RoundTwo, Options.RoundPoints, Options.RoundTwoMinutes);
            SpawnLandMonsters(run);
        }
        logger.LogInformation("Kingdom war {War}: round {Round}", run.Id, round);
    }

    private static EEmpire Left(Run run)
    {
        foreach (var ground in run.Grounds.Values)
        {
            if (!ground.Out) return ground.Kingdom;
        }

        return EEmpire.NEUTRAL;
    }

    /// <summary>The fighters of a kingdom that still have a place in a copy of the war: not fallen three times, nor gone for good</summary>
    private static int Standing(World.World world, Run run, EEmpire kingdom)
    {
        var standing = 0;
        foreach (var fighter in run.Fighters.Values)
        {
            if (fighter.Kingdom == kingdom && world.PlaceOf(fighter.Character)?.Map is { } map && run.Maps.Contains(map)) standing++;
        }

        return standing;
    }

    /// <summary>The fighters of a kingdom in a copy of the war now: a place kept for one who is away does not count here</summary>
    private static int Present(World.World world, Run run, EEmpire kingdom)
    {
        var present = 0;
        foreach (var fighter in run.Fighters.Values)
        {
            if (fighter.Kingdom == kingdom && world.GetPlayerByPid(fighter.Character) is PlayerEntity { LeftTheGame: false, Map: World.Map map } && run.Maps.Contains(map)) present++;
        }

        return present;
    }

    /// <summary>The score of the kingdoms still in, to those who fight</summary>
    private void TellScore(World.World world, Run run)
    {
        run.ScoreChanged = false;
        run.ScoreToldAt = Time.GetTimestamp();
        var (pt, en) = (ScoreLine(run, Language.Pt), ScoreLine(run, Language.En));
        foreach (var fighter in run.Fighters.Values)
        {
            if (world.GetPlayerByPid(fighter.Character) is not PlayerEntity player || player.Map is not World.Map map || !run.Maps.Contains(map)) continue;
            player.Connection.Send(new ChatOutcoming { MessageType = ChatMessageType.NOTICE, Message = Texts.KingdomWar.Score.Format(player.Language, player.Language == Language.En ? en : pt) });
        }
    }

    private static string ScoreLine(Run run, Language language)
    {
        var parts = new List<string>(3);
        foreach (var (kingdom, ground) in run.Grounds)
        {
            if (!ground.Out) parts.Add($"{Name(kingdom)(language)} {run.Scores.GetValueOrDefault(kingdom).Points}");
        }

        return string.Join(", ", parts);
    }
}
