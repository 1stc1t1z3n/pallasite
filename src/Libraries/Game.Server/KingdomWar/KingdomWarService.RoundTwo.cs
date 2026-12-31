using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.KingdomWar;

// Round two on the Holy Land, with its monsters, and the last boss the winner has to kill (docs/design/combat/kingdom-war.md). All on the tick
internal sealed partial class KingdomWarService
{
    internal const int Waiting = 0, RoundOne = 1, RoundTwo = 2, BossRound = 3, BossDown = 4;

    /// <summary>One monster of round two: where it stands, and since when it is dead</summary>
    internal sealed class LandMonster(WarSpawn spawn)
    {
        public WarSpawn Spawn { get; } = spawn;

        public MonsterEntity? Monster { get; set; }

        public long? DiedAt { get; set; }
    }

    private void SpawnLandMonsters(Run run)
    {
        foreach (var spawn in File!.HolyLand!.Monsters!)
        {
            for (var i = 0; i < spawn!.Count; i++)
            {
                var spot = new LandMonster(spawn);
                Put(run, spot);
                run.LandMonsters.Add(spot);
            }
        }
    }

    /// <summary>Stands the monster of a spot; with no free ground it is tried again after the respawn time</summary>
    private void Put(Run run, LandMonster spot)
    {
        spot.Monster = run.Land.SpawnMonster(spot.Spawn.Monster, spot.Spawn.X, spot.Spawn.Y);
        spot.DiedAt = spot.Monster is null ? Time.GetTimestamp() : null;
    }

    private void RespawnLandMonsters(Run run)
    {
        var after = TimeSpan.FromSeconds(File!.HolyLand!.RespawnSeconds);
        foreach (var spot in run.LandMonsters)
        {
            if (spot.DiedAt is { } died && Time.GetElapsedTime(died) >= after) Put(run, spot);
        }
    }

    /// <summary>A monster of the Holy Land died: round two's count for the kingdom that killed, and the last boss gives the bonus</summary>
    internal void LandMonsterDied(MonsterEntity monster)
    {
        if (Current is not { } run) return;
        if (monster == run.Boss)
        {
            if (run.Round != BossRound) return;
            if (Scorer(run, monster.Slayer) is not { } winner)
            {
                Tell(Texts.KingdomWar.BossNobody);
                logger.LogInformation("Kingdom war {War}: the last boss fell with no blow of the winner, no bonus", run.Id);
                Stop();
                return;
            }

            run.Round = BossDown;
            run.RoundStartedAt = Time.GetTimestamp();
            Tell(Texts.KingdomWar.BossFell, Name(winner.Kingdom));
            Award(winner.Kingdom);
            logger.LogInformation("Kingdom war {War}: {Kingdom} killed the last boss and has the bonus", run.Id, winner.Kingdom);
            return;
        }

        foreach (var spot in run.LandMonsters)
        {
            if (spot.Monster != monster) continue;
            (spot.Monster, spot.DiedAt) = (null, Time.GetTimestamp());
            if (run.Round == RoundTwo && Scorer(run, monster.Slayer) is { } scorer) Score(run, scorer.Kingdom, Options.MonsterPoints);
            return;
        }
    }

    /// <summary>The fighter of a kingdom still in the war whose blow it was, or null</summary>
    private static Fighter? Scorer(Run run, PlayerEntity? killer) =>
        killer is not null && run.Fighters.TryGetValue(killer.Player.AccountId, out var fighter) && fighter.Character == killer.Player.Id &&
        !run.Grounds[fighter.Kingdom].Out
            ? fighter
            : null;

    /// <summary>The time of round two is over: the kingdom ahead wins; with no point at all, nobody</summary>
    private static EEmpire? Ahead(World.World world, Run run)
    {
        (EEmpire Kingdom, int Points, long ReachedAt, int Standing)? ahead = null;
        foreach (var ground in run.Grounds.Values)
        {
            if (ground.Out) continue;
            var score = run.Scores.GetValueOrDefault(ground.Kingdom);
            var of = (ground.Kingdom, score.Points, score.ReachedAt, Present(world, run, ground.Kingdom));
            if (ahead is not { } best || KingdomWarScore.Behind(best, of)) ahead = of;
        }

        return ahead is { Points: > 0 } winner ? winner.Kingdom : null;
    }

    /// <summary>The winner is known: the other is moved away, the monsters leave and the last boss appears. False when the war has ended</summary>
    private bool StartBoss(Run run, EEmpire winner)
    {
        var world = services.GetRequiredService<IWorld>();
        if (run.Scores.Count > 0 && world is World.World here) TellScore(here, run);
        LogTotals(run);
        foreach (var ground in run.Grounds.Values) ground.Out |= ground.Kingdom != winner;
        foreach (var spot in run.LandMonsters)
        {
            if (spot.Monster is { } alive) world.DespawnEntity(alive);
        }

        run.LandMonsters.Clear();
        run.Round = BossRound;
        run.RoundStartedAt = Time.GetTimestamp();
        var boss = File!.HolyLand!.Boss!;
        run.Boss = run.Land.SpawnMonster(boss.Monster, boss.X, boss.Y);
        if (run.Boss is null)
        {
            logger.LogError("Kingdom war {War}: the last boss found no free ground, the war is ended", run.Id);
            Stop();
            return false;
        }

        Tell(Texts.KingdomWar.Winner, Name(winner), Options.BossMinutes);
        logger.LogInformation("Kingdom war {War}: {Kingdom} won round two", run.Id, winner);
        return true;
    }
}
