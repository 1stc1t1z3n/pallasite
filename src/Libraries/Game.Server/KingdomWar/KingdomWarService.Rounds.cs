using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.KingdomWar;

// The rounds on the Holy Land and their points (docs/design/kingdom-war.md). All on the tick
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

    /// <summary>A kill on the Holy Land, counted to the killer's kingdom. A fall by anything but a fighter of another kingdom counts for nobody</summary>
    private void Count(Run run, Fighter victim, PlayerEntity fallen)
    {
        if (run.Round == 0 || fallen.Slayer is not { } killer) return;
        if (!run.Fighters.TryGetValue(killer.Player.AccountId, out var scorer) || scorer.Character != killer.Player.Id ||
            scorer.Kingdom == victim.Kingdom || run.Grounds[scorer.Kingdom].Out)
            return;

        var pair = (scorer.Character, victim.Character);
        if (run.Counted.TryGetValue(pair, out var last) && Time.GetElapsedTime(last) < TimeSpan.FromSeconds(Options.SameVictimSeconds)) return;
        var now = Time.GetTimestamp();
        run.Counted[pair] = now;
        var score = run.Scores.GetValueOrDefault(scorer.Kingdom);
        (score.Points, score.ReachedAt) = (score.Points + KingdomWarScore.Of(Options.Points, victim.Level), now);
        run.Scores[scorer.Kingdom] = score;
        run.ScoreChanged = true;
        if (logger.IsEnabled(LogLevel.Information))
        {
            // the points are the one result that cannot be taken back: staff can see where each came from
            logger.LogInformation("Kingdom war {War}: round {Round}, {Killer} (account {KillerAccount}, {KillerKingdom}) killed {Victim} (account {VictimAccount}, {VictimKingdom}, level {Level}): {Points} points, {Total} in all",
                run.Id, run.Round, scorer.Character, fallen.Slayer.Player.AccountId, scorer.Kingdom, victim.Character, fallen.Player.AccountId, victim.Kingdom, victim.Level,
                KingdomWarScore.Of(Options.Points, victim.Level), score.Points);
        }

        if (run.Round == 1 && score.Points >= Options.RoundPoints) EndRoundOne(run);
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

        if (run.Round == 0)
        {
            if (left < 2)
            {
                Tell(Texts.KingdomWar.CalledOff);
                Stop();
                return false;
            }

            StartRound(run, left == 2 ? 2 : 1);
            return true;
        }

        if (left == 0)
        {
            Stop();
            return false;
        }

        if (run.Round == 1)
        {
            if (left < 3) StartRound(run, 2); // one emptied: the two that stay go on
            else if (Time.GetElapsedTime(run.RoundStartedAt) >= TimeSpan.FromMinutes(Options.RoundOneMinutes)) EndRoundOne(run);
        }

        if (run.ScoreChanged && (run.ScoreToldAt is not { } told || Time.GetElapsedTime(told) >= ScoreEvery)) TellScore(world, run);
        return true;
    }

    /// <summary>The kingdom that is behind goes out, and is moved away; round two starts from 0</summary>
    private void EndRoundOne(Run run)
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
        run.Round = 0; // told: StartRound has nothing left to log
        run.Grounds[loser.Kingdom].Out = true;
        Tell(Texts.KingdomWar.RoundLost, Name(loser.Kingdom));
        logger.LogInformation("Kingdom war {War}: {Kingdom} goes out of round one with {Points} points", run.Id, loser.Kingdom, loser.Points);
        StartRound(run, 2);
    }

    private void LogTotals(Run run)
    {
        if (run.Round > 0 && logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("Kingdom war {War}: round {Round} ends: {Score}", run.Id, run.Round, ScoreLine(run));
    }

    private void StartRound(Run run, int round)
    {
        LogTotals(run); // a round one that ended because a kingdom emptied
        run.Round = round;
        run.RoundStartedAt = Time.GetTimestamp();
        run.Scores.Clear();
        run.ScoreChanged = false;
        if (round == 1) Tell(Texts.KingdomWar.RoundOne, Options.RoundPoints, Options.RoundOneMinutes);
        else Tell(Texts.KingdomWar.RoundTwo);
        logger.LogInformation("Kingdom war {War}: round {Round}", run.Id, round);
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
        var line = ScoreLine(run);
        foreach (var fighter in run.Fighters.Values)
        {
            if (world.GetPlayerByPid(fighter.Character) is not PlayerEntity player || player.Map is not World.Map map || !run.Maps.Contains(map)) continue;
            player.Connection.Send(new ChatOutcoming { MessageType = ChatMessageType.NOTICE, Message = Texts.KingdomWar.Score.Format(player.Language, line) });
        }
    }

    private static string ScoreLine(Run run)
    {
        var parts = new List<string>(3);
        foreach (var (kingdom, ground) in run.Grounds)
        {
            if (!ground.Out) parts.Add($"{Name(kingdom)} {run.Scores.GetValueOrDefault(kingdom).Points}");
        }

        return string.Join(", ", parts);
    }
}
